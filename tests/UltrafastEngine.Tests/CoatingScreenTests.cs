// CoatingScreenTests.cs -- the nonlinear coating (and the fitting plugin's kerr / freeCarriers) on an exact carried transverse profile as a pointwise
// thin screen (Physics/PointwiseScreen.cs, work package S3.2): every grid point runs the 1-D path at its own intensity.
// Analytic references (computed here): a thin Kerr layer without dispersion or self-steepening multiplies A(t) by exp(i k0 n2L I(t)), so the phase at the
// pulse peak of a point is B0 I(r) / I0 with B0 = k0 n2L I0; near the axis phi(r) = B0 exp(-2 r^2 / w^2) ~ B0 - 2 B0 r^2 / w^2 = -k r^2 / (2 f), so
// f = k w^2 / (4 B0); the 1-D envelope equation is invariant under A -> c A, area -> c^2 area, so a point equals the 1-D run at the same intensity;
// K-photon carriers below depletion grow as the integral of I^K, so rho(r) = rho0 (I(r) / I0)^K; the paraxial moment theorem (Siegman, Lasers, ch. 17)
// makes <r^2>(z) after a thin phase screen depend on the screen through <r dphi/dr> (first order in z), which for the Gaussian phase on a Gaussian
// beam and a Gaussian pulse is that of a lens of focal length 4 sqrt(2) f (a quarter of the near-axis power in space, 1 / sqrt 2 of the peak in time).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Engine;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Pulses;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Specs;
using UltrafastEngine.Transverse;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Nonlinear coating on a carried transverse profile: the pointwise thin screen (Kerr lens, radial B, radial carriers)")]
    public class CoatingScreenTests
    {
        private const double Lam = 1030e-9, W0 = 0.5e-3, N2L = 2.5e-23;

        private static JsonObject Source(int points = 384, double radius = 4 * W0) =>
            O("id", "src", "type", "gap", "lengthM", 0.0, "material", "Vacuum", "transverse", O("model", "radial", "points", points, "radiusM", radius, "spectralSamples", 1, "initialProfile", O("kind", "gaussian", "radiusM", W0)));
        private static RunSpec Run(double peakW, JsonObject extra = null)
        {
            var e = O("grid", O("auto", false, "n", 2048, "windowS", 4e-12), "physics", O("selfSteepening", false, "raman", false), "stepper", O("tolerance", 1e-12));
            if (extra != null) foreach (var kv in extra) e.Set(kv.Key, kv.Value);
            return Spec(O("shape", "gaussian", "centerWavelengthM", Lam, "durationFwhmS", 100e-15, "peakPowerW", peakW), e);
        }
        /// <summary>The peak power for an on-axis B of <paramref name="b"/> rad (I0 = 2 P / (pi w^2)).</summary>
        private static double PeakFor(double b) => b * (Math.PI * W0 * W0 / 2) / (W(Lam) / C * N2L);
        /// <summary>A Gaussian pulse carrying an exact Gaussian profile (the source's output).</summary>
        private static PulseField Input(double peakW, int points = 384) => Go(Sys(Source(points)), Run(peakW)).Output;

        private static CoatingSolution Flat(FrequencyGrid g, double n2L, JsonObject carriers = null)
        {
            var s = new CoatingSolution { N2Leff = g.OmegaAbsolute.Select(w => n2L).ToArray(), N2LeffCarrier = n2L, Reflectance = double.NaN, Source = "test table" };
            if (carriers != null) { s.CarrierEnhancement = 1; s.CarrierPeakEnhancement = 1; s.CarrierPathM = 1e-6; s.CarrierIndex = 2.0; }
            return s;
        }
        private static CoatingNonlinearSegment Segment(double n2L, JsonObject carriers = null) => new CoatingNonlinearSegment
        {
            TableSolver = g => Flat(g, n2L, carriers), Carriers = carriers, SelfSteepening = false, Key = "screen-test",
            Area = p => p.Profile != null ? Tuple.Create(p.Profile.PeakIntensityAreaM2(), PointwiseScreen.ProfileAreaSource) : Tuple.Create(Math.PI * W0 * W0 / 2, "test"),
        };
        /// <summary>A context with a fixed-step RK4IP of 400 steps: for a pure phase exp(i theta) the RK4 error per step is theta^5 / 120 (2e-14 rad in total at
        /// B = 1), below the 1e-10 the tests ask (the default adaptive tolerance 1e-6 gives 3e-6 of B).</summary>
        private static ActiveContext Tight() => new ActiveContext { Run = new CompiledRun { Run = new RunSpec { Stepper = new StepperSettings { Method = "rk4ip", FixedSteps = 400 } } } };
        private static CoreSegmentHost Host(out Dictionary<string, double> values) { values = new Dictionary<string, double>(); return new CoreSegmentHost("m", null, values, new List<string>(), new List<string>()); }
        private static JsonObject Carriers3() => O("material", "H", "order", 3, "sigmaK", 3e-37, "neutralDensityM3", 2e28, "effectiveMass", 0.5, "collisionTimeS", 1e-15, "model", "level1");

        /// <summary>The input field of point m in time (sqrt(W/m^2)).</summary>
        private static Complex[] PointIn(PulseField p, int m)
        {
            int n = p.Grid.N; var e = TransverseOps.Expand(p.Ax, p.Grid.OmegaAbsolute, p.Profile);
            var a = new Complex[n]; Array.Copy(e, m * n, a, 0, n);
            return new PulseField(p.Grid, a, new Complex[n]).TemporalAx();
        }

        [Test(Category = "transverse", Slow = true, Reference = "thin Kerr layer without dispersion or self-steepening: A(t) -> A(t) exp(i k0 n2L I(t)), so the phase at the pulse peak of each grid point is B0 I(r) / I0 (B0 = k0 n2L I0); the Gaussian profile gives I(r) / I0 = exp(-2 r^2 / w^2)", Tolerance = "1e-10 of B0 against k0 n2L I_m (the point's own intensity); 1e-6 for I_m / I0 against exp(-2 r^2 / w^2) (sampling of the profile on the Hankel grid)")]
        public void KerrScreen_PhaseAtEveryPoint_IsB0TimesTheLocalIntensity()
        {
            double b0 = 0.5, k0 = W(Lam) / C;
            var p = Input(PeakFor(b0));
            var seg = Segment(N2L); var host = Host(out _);
            var s = seg.RunPointwise(p, seg.Solve(p, host), host, Tight(), 1, true);
            var B = p.Profile.Basis;
            int j = Array.IndexOf(PulseMetrics.TemporalPower(p), PulseMetrics.TemporalPower(p).Max());
            double i0 = k0 * N2L > 0 ? b0 / (k0 * N2L) : 0, worst = 0, worstShape = 0;
            for (int m = 0; m < B.M; m++)
            {
                var tin = PointIn(p, m); var tout = s.Points[m].TemporalAx();
                double im = tin[j].Real * tin[j].Real + tin[j].Imaginary * tin[j].Imaginary;
                if (im < 1e-8 * i0) continue;
                double ph = (tout[j] / tin[j]).Phase;
                worst = Math.Max(worst, Math.Abs(ph - k0 * N2L * im) / b0);
                worstShape = Math.Max(worstShape, Math.Abs(im / i0 - Math.Exp(-2 * B.Radius[m] * B.Radius[m] / (W0 * W0))));
            }
            Console.WriteLine("  largest phase error / B0 = " + worst.ToString("G3") + "; largest |I_m / I0 - exp(-2 r^2 / w^2)| = " + worstShape.ToString("G3"));
            Assert.Less(worst, 1e-10, "phase at the peak = k0 n2L I_m at every point");
            Assert.Less(worstShape, 1e-6, "I_m / I0 = exp(-2 r^2 / w^2)");
        }

        [Test(Category = "transverse", Slow = true, Reference = "phi(r) = B0 exp(-2 r^2 / w^2) = B0 - 2 B0 r^2 / w^2 + O(r^4) = -k r^2 / (2 f) near the axis, so f = k w^2 / (4 B0) (k = omega_0 / c in vacuum; focusing phase as TransverseOps.ApplyLens)", Tolerance = "1e-3 relative (least-squares fit a + c r^2 + d r^4 over r < 0.1 w); the reported coatingKerrLensFocalLengthM 1e-3")]
        public void KerrScreen_QuadraticPhaseNearTheAxis_GivesTheKerrLensFocalLength()
        {
            double b0 = 0.3, k = W(Lam) / C, fExpected = k * W0 * W0 / (4 * b0);
            var p = Input(PeakFor(b0));
            var seg = Segment(N2L); var host = Host(out var values);
            var s = seg.RunPointwise(p, seg.Solve(p, host), host, Tight(), 1, true);
            var B = p.Profile.Basis;
            int j = Array.IndexOf(PulseMetrics.TemporalPower(p), PulseMetrics.TemporalPower(p).Max());
            var rs = new List<double>(); var ph = new List<double>();
            for (int m = 0; m < B.M; m++)
            {
                if (B.Radius[m] >= 0.1 * W0) continue;
                rs.Add(B.Radius[m]); ph.Add((s.Points[m].TemporalAx()[j] / PointIn(p, m)[j]).Phase);
            }
            // least squares phi = a + c r^2 + d r^4 (normal equations, 3 x 3)
            var A = new double[3, 3]; var y = new double[3];
            for (int i = 0; i < rs.Count; i++)
            {
                double r2 = rs[i] * rs[i]; var v = new[] { 1, r2, r2 * r2 };
                for (int a = 0; a < 3; a++) { y[a] += v[a] * ph[i]; for (int b = 0; b < 3; b++) A[a, b] += v[a] * v[b]; }
            }
            var c = Solve3(A, y);
            double f = -k / (2 * c[1]);
            Console.WriteLine("  " + rs.Count + " points below 0.1 w; fitted f = " + f.ToString("G8") + " m, k w^2 / (4 B0) = " + fExpected.ToString("G8") + " m");
            Assert.Close(fExpected, f, 1e-3, 0, "focal length from the near-axis phase");
            // the run reports it (w from the second moment of the carried profile)
            var r = Go(Sys(Source(), Coating()), Run(PeakFor(b0)));
            var v2 = r.Records.First(x => x.Id == "c").Values;
            Console.WriteLine("  reported: f = " + v2["coatingKerrLensFocalLengthM"].ToString("G8") + " m, kerrBRad = " + v2["kerrBRad"].ToString("G8") + ", beam-averaged B = " + v2["coatingBeamAveragedBRad"].ToString("G8"));
            Assert.Close(fExpected, v2["coatingKerrLensFocalLengthM"], 1e-3, 0, "reported coatingKerrLensFocalLengthM");
            Assert.Close(b0, v2["kerrBRad"], 1e-4, 0, "kerrBRad = B0 on the axis");
            Assert.Close(b0 / 2, v2["coatingBeamAveragedBRad"], 1e-4, 0, "fluence-weighted B of a Gaussian = B0 / 2");
            Assert.True(r.Output.Profile.Exact && r.Output.Profile.Origin == "c", "the profile stays exact, origin = the coating");
        }

        private static double[] Solve3(double[,] a, double[] b)
        {
            var m = (double[,])a.Clone(); var x = (double[])b.Clone();
            for (int i = 0; i < 3; i++)
            {
                int piv = i; for (int r = i + 1; r < 3; r++) if (Math.Abs(m[r, i]) > Math.Abs(m[piv, i])) piv = r;
                for (int c = 0; c < 3; c++) { var t = m[i, c]; m[i, c] = m[piv, c]; m[piv, c] = t; } { var t = x[i]; x[i] = x[piv]; x[piv] = t; }
                for (int r = i + 1; r < 3; r++) { double f = m[r, i] / m[i, i]; for (int c = i; c < 3; c++) m[r, c] -= f * m[i, c]; x[r] -= f * x[i]; }
            }
            var s = new double[3];
            for (int i = 2; i >= 0; i--) { double v = x[i]; for (int c = i + 1; c < 3; c++) v -= m[i, c] * s[c]; s[i] = v / m[i, i]; }
            return s;
        }

        private static JsonObject Coating(JsonObject carriers = null)
        {
            var op = O("kind", "coating", "gammaTable", O("wavelengthsNm", new[] { 1030.0 }, "n2LeffM3PerW", new[] { N2L }), "selfSteepening", false);
            if (carriers != null) op.Set("carriers", carriers);
            var t = O("id", "c", "type", "transform"); t.Set("operators", A(op)); return t;
        }
        private static JsonObject Gap(double d) => O("id", "g", "type", "gap", "lengthM", d, "material", "Vacuum", "transverse", O("model", "radial", "points", 384, "radiusM", 4 * W0, "spectralSamples", 1));

        [Test(Category = "transverse", Reference = "paraxial moment theorem (Siegman, Lasers, ch. 17; Vlasov, Petrishchev & Talanov 1971): after a thin phase screen <r^2>(z) = <r^2>0 + (2 z / k) <r dphi/dr> + O(z^2), the average over the beam's energy in r and t (the spectrally weighted moment, by Parseval); for phi = B0 p(t) exp(-2 r^2 / w^2) on a Gaussian beam and a Gaussian pulse (power shape p) <r dphi/dr> = -(B0 / 2) (integral p^2 / integral p) = -B0 / (2 sqrt 2), the value of a thin lens of focal length 4 sqrt(2) f (f = k w^2 / (4 B0), the near-axis lens at the pulse peak); the O(z^2) terms differ by O(B0^2)", Tolerance = "3e-3 on the ratio (w_free^2 - w^2) screen / lens against its exact value with the O(z^2) terms (ExactScreenOverLensRatio, 0.9907 at B0 = 0.05; the rest is the interpolation between 48 stored frequencies); 1e-3 relative on the second-moment radius after a gap of one Rayleigh length (B0 = 0.05, 48 stored frequencies; radii weighted bin by bin over the spectrum)")]
        public void KerrScreen_PlusAGap_GivesTheSecondMomentRadiusOfTheEquivalentThinLens()
        {
            double b0 = 0.05, k = W(Lam) / C, f = k * W0 * W0 / (4 * b0), zr = k * W0 * W0 / 2;
            var src = Source(); src.GetObject("transverse").Set("spectralSamples", 48);
            var gap = Gap(zr); gap.GetObject("transverse").Set("spectralSamples", 48);
            var screen = Go(Sys(src, Coating(), gap), Run(PeakFor(b0)));
            double Wr(RunResult r) => TransverseOps.SecondMomentRadius(r.Output.Profile, r.Output).Wx;
            double wScreen = Wr(screen);
            double WLens(double fl) => Wr(Go(Sys(src, O("id", "l", "type", "lens", "focalLengthM", fl), gap), Run(PeakFor(b0))));
            double wFree = Wr(Go(Sys(src, gap), Run(PeakFor(b0))));
            double wEq = WLens(4 * Math.Sqrt(2) * f), wf = WLens(f);
            Console.WriteLine("  w after z_R: free " + wFree.ToString("G8") + ", screen " + wScreen.ToString("G8") + ", lens 4 sqrt2 f " + wEq.ToString("G8") + ", lens f " + wf.ToString("G8") + " m; (w_free^2 - w^2) screen / lens = " + ((wFree * wFree - wScreen * wScreen) / (wFree * wFree - wEq * wEq)).ToString("G6"));
            // the Kerr part of w^2 (w_free^2 - w^2 is about 2 % of w^2 here, so a tolerance on w alone would hide a wrong lens): screen / lens = 1 - O(B0)
            double ratio = (wFree * wFree - wScreen * wScreen) / (wFree * wFree - wEq * wEq);
            Assert.Close(ExactScreenOverLensRatio(b0), ratio, 3e-3, 0, "(w_free^2 - w^2) of the screen over that of the thin lens at 4 sqrt(2) f");
            Assert.Close(wEq, wScreen, 1e-3, 0, "second-moment radius after the screen and a gap = thin lens at 4 sqrt(2) f");
            Assert.Greater(Math.Abs(wScreen - wf) / wf, 5e-3, "and not the lens at the near-axis peak f");
            Assert.Less(wScreen, wFree, "the Kerr screen focuses");
        }

        /// <summary>The exact (w_free^2 - w^2) of the screen over that of the thin lens of 4 sqrt(2) f, one Rayleigh length z_R = k w^2 / 2 behind a waist:
        /// (1 / sqrt 2 - 4 B0 / (9 sqrt 3)) / (1 / sqrt 2 - B0 / 8) (derivation in the test's Reference).</summary>
        public static double ExactScreenOverLensRatio(double b0) => (1 / Math.Sqrt(2) - 4 * b0 / (9 * Math.Sqrt(3))) / (1 / Math.Sqrt(2) - b0 / 8);

        [Test(Category = "transverse", Slow = true, Reference = "paraxial moment theorem, exact for free propagation (Siegman, Lasers, ch. 17): <r^2>(z) = <r^2>0 + (2 z / k) <r dphi/dr> + (z^2 / k^2) <|grad E|^2> / <|E|^2>, averages over r and t (Parseval). For phi = B0 p(t) exp(-2 r^2 / w^2) on a Gaussian beam at its waist and a Gaussian pulse: <r dphi/dr> = -B0 / (2 sqrt 2), <|grad phi|^2> = 8 B0^2 / (9 sqrt(3) w^2) (integral p^3 / integral p = 1 / sqrt 3); a thin lens F: w^2 = w0^2 ((1 - z/F)^2 + (z/z_R)^2). At z = z_R and F = 4 sqrt(2) f: (w_free^2 - w^2) screen / lens = (1/sqrt2 - 4 B0 / (9 sqrt 3)) / (1/sqrt2 - B0 / 8): 0.94121 at B0 = 0.3, 0.99441 at 0.03", Tolerance = "1e-3 on the ratio with 192 stored frequencies, 3e-3 with 48 (measured 5e-4 / 1e-4 and 2e-3: the linear interpolation of the stored profile between frequencies, second order in their spacing); the radius is the bin-by-bin spectrally weighted second moment")]
        public void KerrScreen_PlusAGap_MatchesTheExactMomentFormula()
        {
            double k = W(Lam) / C, zr = k * W0 * W0 / 2;
            foreach (var (b0, samples, tol) in new[] { (0.3, 192, 1e-3), (0.03, 192, 1e-3), (0.3, 48, 3e-3) })
            {
                double f = k * W0 * W0 / (4 * b0);
                var src = Source(); src.GetObject("transverse").Set("spectralSamples", samples);
                var gap = Gap(zr); gap.GetObject("transverse").Set("spectralSamples", samples);
                double Wr(RunResult r) => TransverseOps.SecondMomentRadius(r.Output.Profile, r.Output).Wx;
                double wScreen = Wr(Go(Sys(src, Coating(), gap), Run(PeakFor(b0))));
                double wLens = Wr(Go(Sys(src, O("id", "l", "type", "lens", "focalLengthM", 4 * Math.Sqrt(2) * f), gap), Run(PeakFor(b0))));
                double wFree = Wr(Go(Sys(src, gap), Run(PeakFor(b0))));
                double ratio = (wFree * wFree - wScreen * wScreen) / (wFree * wFree - wLens * wLens), exact = ExactScreenOverLensRatio(b0);
                Console.WriteLine("  B0 = " + b0 + ", " + samples + " stored frequencies: ratio " + ratio.ToString("G6") + ", exact " + exact.ToString("G6") + " (" + (ratio / exact - 1).ToString("G3") + ")");
                Assert.Close(exact, ratio, tol, 0, "(w_free^2 - w^2) of the screen over that of the lens at 4 sqrt(2) f, B0 = " + b0 + ", " + samples + " samples");
            }
        }

        [Test(Category = "transverse", Reference = "a Gaussian beam of waist w (the same at every frequency) after free space z: w^2(omega) = w^2 (1 + (2 c z / (omega w^2))^2) at each frequency, so the beam's second moment is the spectrum-weighted mean of it (computed here bin by bin on the grid's spectrum)", Tolerance = "2e-6 relative on w^2 (the non-paraxial k_z, (lambda / pi w)^2 = 4e-7; the moments interpolated between 48 stored frequencies); the same to 2e-6 on two grids")]
        public void SpectralSecondMoment_OfAFreeGaussianBeam_IsTheSpectrumWeightedMeanOnAnyGrid()
        {
            double zr = W(Lam) / C * W0 * W0 / 2;
            var src = Source(); src.GetObject("transverse").Set("spectralSamples", 48);
            var gap = Gap(zr); gap.GetObject("transverse").Set("spectralSamples", 48);
            foreach (var grid in new[] { O("auto", false, "n", 2048, "windowS", 4e-12), O("auto", false, "n", 4096, "windowS", 9e-12) })
            {
                var r = Go(Sys(src, gap), Spec(O("shape", "gaussian", "centerWavelengthM", Lam, "durationFwhmS", 100e-15, "peakPowerW", 1e3), O("grid", grid)));
                var p = r.Output; var om = p.Grid.OmegaAbsolute;
                double s0 = 0, s1 = 0;
                for (int i = 0; i < om.Length; i++)
                {
                    double e = p.Ax[i].Real * p.Ax[i].Real + p.Ax[i].Imaginary * p.Ax[i].Imaginary; if (e == 0) continue;
                    double q = 2 * C * zr / (om[i] * W0 * W0); s0 += e; s1 += e * W0 * W0 * (1 + q * q);
                }
                double exact = s1 / s0, wNew = TransverseOps.SecondMomentRadius(p.Profile, p).Wx, wBand = p.Profile.SecondMomentRadius().Wx;
                Console.WriteLine("  n " + p.Grid.N + ": w^2 bin by bin / exact - 1 = " + (wNew * wNew / exact - 1).ToString("G3") + "; by the bands of the stored frequencies: " + (wBand * wBand / exact - 1).ToString("G3"));
                Assert.Close(exact, wNew * wNew, 2e-6, 0, "spectrally weighted w^2 of the free beam after z_R, n = " + p.Grid.N);
            }
        }

        [Test(Category = "transverse", Slow = true, Reference = "scaling invariance of the 1-D envelope equation: A -> c A with area -> c^2 area gives the same intensity and the output c A'; so the point nearest the axis equals the 1-D run of the pulse at the area 1 / |P_m|^2 (its intensity)", Tolerance = "1e-10 of the peak field")]
        public void KerrScreen_PointNearTheAxis_EqualsTheOneDimensionalRunAtItsIntensity()
        {
            var p = Input(PeakFor(0.8));
            var B = p.Profile.Basis; int m0 = Enumerable.Range(0, B.M).OrderBy(m => B.Radius[m]).First(), nf = p.Profile.Omega.Length;
            var seg = Segment(N2L); var host = Host(out _);
            var s = seg.RunPointwise(p, seg.Solve(p, host), host, Tight(), 1, true);
            var pm = p.Profile.Data[m0 * nf];
            double aM = 1 / (pm.Real * pm.Real + pm.Imaginary * pm.Imaginary);
            var seg1 = Segment(N2L); seg1.Area = q => Tuple.Create(aM, "the point's area");
            var oneD = new PulseField(p.Grid, p.Ax, p.Ay);
            var r1 = seg1.Run(oneD, Host(out _), Tight(), 1, true, out _);
            double mx = 0, d = 0;
            for (int i = 0; i < p.Grid.N; i++) { var e = pm * r1.Ax[i]; mx = Math.Max(mx, e.Magnitude); d = Math.Max(d, (e - s.Points[m0].Ax[i]).Magnitude); }
            Console.WriteLine("  r = " + (B.Radius[m0] * 1e6).ToString("G4") + " um: max |E_point - P_m A_1D| / max = " + (d / mx).ToString("G3"));
            Assert.Less(d / mx, 1e-10, "point = 1-D run at its intensity");
        }

        [Test(Category = "transverse", Slow = true, Reference = "K-photon carriers below depletion: rho = sigma_K rho_N integral I^K dt, so rho(r) = rho0 (I(r) / I0)^K at every point; for a Gaussian beam rho ~ exp(-2 K r^2 / w^2), 1/e radius w / sqrt(2 K)", Tolerance = "1e-6 relative per point; carrierRadiusM 1e-5 against w / sqrt(2 K) exp(K r0^2 / w^2) (the grid's largest density is at its first radius r0, not on the axis)")]
        public void Carriers_RadialDensity_FollowsTheIntensityToThePowerK()
        {
            int K = 3;
            var p = Input(PeakFor(0.3) * 0.01);
            var seg = Segment(0, Carriers3()); var host = Host(out var values);
            var s = seg.RunPointwise(p, seg.Solve(p, host), host, Tight(), 1, false);
            var rho = s.PointValues("peakCarrierDensityM3"); var I = s.PeakIntensityIn;
            int top = s.MostLoaded; double worst = 0;
            for (int m = 0; m < rho.Length; m++)
            {
                double expected = rho[top] * Math.Pow(I[m] / I[top], K);
                if (expected < 1e-6 * rho[top]) continue;
                worst = Math.Max(worst, Math.Abs(rho[m] / expected - 1));
            }
            s.Report(host, null, "coating"); double rad = s.ReportCarriers(host);
            Console.WriteLine("  rho_max = " + rho[top].ToString("G4") + " m^-3; largest |rho / (rho0 (I/I0)^K) - 1| = " + worst.ToString("G3") + "; carrierRadiusM = " + rad.ToString("G8") + ", w / sqrt(2K) = " + (W0 / Math.Sqrt(2 * K)).ToString("G8"));
            Assert.Greater(rho[top], 0, "carriers are made");
            Assert.Less(worst, 1e-6, "rho(r) = rho0 (I / I0)^K");
            // the largest density on the grid is at the first radius r0 (no point on the axis): sum w rho / (pi rho(r0)) = (w^2 / 2K) exp(2 K r0^2 / w^2)
            double r0 = p.Profile.Basis.Radius[top], aExpected = W0 / Math.Sqrt(2 * K) * Math.Exp(K * r0 * r0 / (W0 * W0));
            Assert.Close(aExpected, rad, 1e-5, 0, "carrier 1/e radius (w / sqrt(2K), referred to the grid's first radius)");
            Assert.Close(rho[top], values["peakCarrierDensityM3"], 1e-12, 0, "peakCarrierDensityM3 = the largest over the points");
        }

        [Test(Category = "transverse", Slow = true, Reference = "conservation: a Kerr phase (no self-steepening, flat n2 Leff) keeps |A(t)| at every point", Tolerance = "1e-12 per point, 1e-10 total")]
        public void Energy_IsConservedPerPointByTheKerrScreen()
        {
            var p = Input(PeakFor(1.0));
            var seg = Segment(N2L); var host = Host(out _);
            var s = seg.RunPointwise(p, seg.Solve(p, host), host, Tight(), 1, true);
            var q = s.Collapse("c");
            double worst = 0;
            for (int m = 0; m < s.M; m++) if (s.FluenceIn[m] > 0) worst = Math.Max(worst, Math.Abs(s.FluenceOut[m] / s.FluenceIn[m] - 1));
            double e0 = p.TotalEnergyJ(), e1 = q.TotalEnergyJ();
            Console.WriteLine("  Kerr: largest per-point change " + worst.ToString("G3") + ", total " + Math.Abs(e1 / e0 - 1).ToString("G3"));
            Assert.Less(worst, 1e-12, "Kerr: energy per point");
            Assert.Less(Math.Abs(e1 / e0 - 1), 1e-10, "Kerr: total energy");
        }

        private const double Hbar = 1.054571817e-34;

        [Test(Category = "transverse", Slow = true, Reference = "photon accounting of K-photon ionisation (Couairon & Mysyrowicz, Phys. Rep. 441, 47 (2007)): every carrier takes K photons, so with no collisions, no recombination and the carrier-value Drude term (frequencyResolved false: no drift energy) the energy absorbed per area at a grid point is K hbar omega_0 Leff times the carrier density averaged through the layer; the reported density is the one at the layer's entrance, and the layer's own depletion lowers the mean by (K^2 / (2 sqrt(2K - 1))) a for a Gaussian pulse (a the point's absorbed fraction; derived here: rho(z) follows I(z)^K, the local loss fraction goes as I^(K-1), and int I^p dt is proportional to p^(-1/2)); the area-weighted sum is the reported freeCarrierAbsorbedJ; output + absorbed = input (loss budget)", Tolerance = "per point (density above 1e-3 of the largest) 3 (K a)^2 + 1e-13 / a (the absorbed energy is input - output: rounding) around 1 - (K^2 / (2 sqrt(2K - 1))) a (second order in the depletion; measured -0.6708 K a against the analytic -0.6708 K a for K = 3); freeCarrierAbsorbedJ 1e-12 of the sum; budget 1e-9 of the input energy")]
        public void Carriers_AbsorbedEnergyPerPoint_IsKPhotonsPerCarrier()
        {
            int K = 3; double leff = 1e-6, depletion = K * K / (2 * Math.Sqrt(2 * K - 1));
            var p = Input(PeakFor(1.0), 128);
            double w0 = p.Grid.ReportOmega;
            foreach (double sigma in new[] { 3e-39, 3e-41 })
            {
                var c = O("material", "H", "order", K, "sigmaK", sigma, "neutralDensityM3", 2e28, "effectiveMass", 0.5, "model", "level1", "frequencyResolved", false);
                var seg = Segment(0, c); var host = Host(out var values);
                var s = seg.RunPointwise(p, seg.Solve(p, host), host, Tight(), 1, false);
                var rho = s.PointValues("peakCarrierDensityM3");
                int top = s.MostLoaded, bad = -1; double worst = 0, sumAbs = 0, aTop = 0;
                for (int m = 0; m < s.M; m++)
                {
                    if (double.IsNaN(rho[m]) || double.IsNaN(s.AbsorbedJPerM2[m])) continue;
                    sumAbs += s.Basis.Weights[m] * s.AbsorbedJPerM2[m];
                    if (rho[m] < 1e-3 * rho[top]) continue;
                    // the absorbed energy is input - output of the point: rounding of about 1e-14 of its energy, divided by a
                    double am = s.AbsorbedJPerM2[m] / s.FluenceIn[m], ratio = s.AbsorbedJPerM2[m] / (K * Hbar * w0 * rho[m] * leff);
                    double dev = Math.Abs(ratio - (1 - depletion * am)), tol = 3 * K * K * am * am + 1e-13 / am;
                    if (m == top) { aTop = am; Console.WriteLine("    axis: ratio - 1 = " + (ratio - 1).ToString("G6") + ", analytic first order " + (-depletion * am).ToString("G6")); }
                    if (dev / tol > worst) { worst = dev / tol; bad = m; }
                }
                s.Collapse("c"); s.Report(host, null, "coating");
                Console.WriteLine("  sigmaK " + sigma.ToString("G3") + ": rho_max " + rho[top].ToString("G4") + " m^-3, absorbed fraction on the axis " + aTop.ToString("G4") + "; largest deviation / tolerance " + worst.ToString("G3") + " (point " + bad + ")");
                Assert.Less(worst, 1, "sigmaK " + sigma.ToString("G3") + ": absorbed energy per area = K hbar omega_0 rho Leff (1 - (K^2 / (2 sqrt(2K - 1))) a) at every point");
                Assert.Close(sumAbs, values["freeCarrierAbsorbedJ"], 1e-12, 0, "freeCarrierAbsorbedJ = the area-weighted sum of the points' absorbed energy");
            }
            // the loss budget of the run: output + booked absorption = input
            var r = Go(Sys(Source(128), Coating(O("material", "H", "order", K, "sigmaK", 3e-37, "neutralDensityM3", 2e28, "effectiveMass", 0.5, "model", "level1", "leffM", leff, "enhancement", 1.0, "layerIndex", 2.0))), Run(PeakFor(1.0)));
            double ein = Input(PeakFor(1.0), 128).TotalEnergyJ(), eout = r.Output.TotalEnergyJ(), abs = r.Records.First(x => x.Id == "c").Values["freeCarrierAbsorbedJ"];
            Assert.Close(ein, eout + abs, 1e-9, 0, "out + absorbed = in");
            Assert.True(r.Output.Profile.Exact, "the profile stays exact");
        }

        [Test(Category = "transverse", Reference = "definition: the plain kerr operator on an exact carried profile runs the same pointwise screen (S0 decision closed): the profile stays exact and its on-axis phase is B0", Tolerance = "kerrBRad 1e-4; Kerr-lens focal length 1e-3")]
        public void KerrOperator_OnACarriedProfile_RunsThePointwiseScreen()
        {
            double b0 = 0.3, k = W(Lam) / C;
            var t = O("id", "c", "type", "transform"); t.Set("operators", A(O("kind", "kerr", "n2LeffM3PerW", N2L, "selfSteepening", false)));
            var r = Go(Sys(Source(), t), Run(PeakFor(b0)));
            var v = r.Records.First(x => x.Id == "c").Values;
            Assert.True(r.Output.Profile.Exact && r.Output.Profile.Origin == "c", "profile exact, origin = the kerr element");
            Assert.Close(b0, v["kerrBRad"], 1e-4, 0, "on-axis B");
            Assert.Close(k * W0 * W0 / (4 * b0), v["coatingKerrLensFocalLengthM"], 1e-3, 0, "Kerr-lens focal length");
            // with an explicit area: the 1-D path, the profile is left as it was (uniform phase) and marked not exact only by a coating
            var t2 = O("id", "c", "type", "transform"); t2.Set("operators", A(O("kind", "coating", "gammaTable", O("wavelengthsNm", new[] { 1030.0 }, "n2LeffM3PerW", new[] { N2L }), "selfSteepening", false, "beamRadiusM", W0)));
            var r2 = Go(Sys(Source(), t2), Run(PeakFor(b0)));
            Assert.False(r2.Output.Profile.Exact, "an explicit area on a coating keeps the 1-D path and marks the profile not exact");
        }

        private static JsonArray Layers() => new JsonArray(Enumerable.Range(0, 25).Select(i => (JsonValue)(i % 2 == 0 ? O("n", 2.1, "name", "H", "qwot", 1.0) : O("n", 1.45, "name", "L", "qwot", 1.0))).ToArray());

        [Test(Category = "coatings", Reference = "definition: a core mirror with coating.nonlinear (a 25-layer quarter-wave stack, Level 1.5 carriers) and no explicit area runs the pointwise screen on an exact carried profile: the profile stays exact with origin = the mirror, the summary has the on-axis B, the Kerr lens, the radial carrier numbers; the stack and the depth fields are solved once per bounce")]
        public void CoreMirror_LevelOneAndAHalf_OnACarriedProfile_RunsAsAPointwiseScreen()
        {
            var mats = O("inc", O("index", O("kind", "constant", "value", 1.0)), "sub", O("index", O("kind", "constant", "value", 1.45)));
            var nl = O("n2M2PerW", O("H", 7e-19, "L", 2.5e-20), "selfSteepening", true, "carriers", O("material", "H", "order", 3, "sigmaK", 3e-37, "neutralDensityM3", 2e28, "effectiveMass", 0.5, "collisionTimeS", 1e-15, "model", "level1.5"));
            var coat = O("kind", "stack", "designWavelengthM", Lam, "layers", Layers()); coat.Set("nonlinear", nl);
            var sys = O("format", "ultrafast-system", "version", 2, "name", "screen mirror", "materials", mats);
            sys.Set("elements", A(Source(128), O("id", "m", "type", "mirror", "before", "inc", "after", "sub", "aoiDeg", 0.0, "planeOfIncidenceDeg", 0.0, "coating", coat)));
            long d0 = CoatingNonlinearSegment.DepthSolveCount;
            var sw = Stopwatch.StartNew();
            var r = Go(Systems.SystemDescription.FromJson(sys), Run(2e9));
            double t = sw.Elapsed.TotalSeconds;
            var v = r.Records.First(x => x.Id == "m").Values;
            Console.WriteLine("  128 points, Level 1.5: " + t.ToString("G3") + " s; kerrBRad " + v["kerrBRad"].ToString("G4") + ", f " + v["coatingKerrLensFocalLengthM"].ToString("G4") + " m, peak density " + v["peakCarrierDensityM3"].ToString("G4") + " m^-3, carrier radius " + (v["carrierRadiusM"] * 1e3).ToString("G4") + " mm, depth solves " + (CoatingNonlinearSegment.DepthSolveCount - d0));
            Assert.True(r.Output.Profile.Exact && r.Output.Profile.Origin == "m", "profile exact, origin = the mirror");
            foreach (var key in new[] { "kerrBRad", "coatingBeamAveragedBRad", "coatingKerrLensFocalLengthM", "peakCarrierDensityM3", "carrierRadiusM", "freeCarrierAbsorbedJ" })
                Assert.True(v.ContainsKey(key) && v[key] > 0, key + " reported");
            Assert.True(CoatingNonlinearSegment.DepthSolveCount - d0 <= 1, "the depth fields are solved once");
            Assert.Less(v["carrierRadiusM"], W0, "the carriers are narrower than the beam");
        }

        [Test(Category = "transverse", Slow = true, Reference = "conservation: a Kerr phase keeps |E_m(t)| at every point, so the fluence profile and the second-moment radius after the screen equal the input's; the collapsed profile (at least 48 stored frequencies, whatever the input's) must give them back when re-expanded, although SPM gives every radius its own spectrum", Tolerance = "re-expanded fluence 3e-3 of the peak fluence at every point, second-moment radius 1e-3 relative (B0 = 1, sources with 1 and 48 stored frequencies; measured values printed)")]
        public void KerrScreen_CollapsedProfile_KeepsTheFluenceAndRadius_EvenFromAOneSampleSource()
        {
            foreach (int samples in new[] { 1, 48 })
            {
                var src = Source(128); src.GetObject("transverse").Set("spectralSamples", samples);
                var p = Go(Sys(src), Run(PeakFor(1.0))).Output;
                var seg = Segment(N2L); var host = Host(out var values);
                var s = seg.RunPointwise(p, seg.Solve(p, host), host, Tight(), 1, true);
                var q = s.Collapse("c"); s.Report(host, null, "coating");
                int n = p.Grid.N; var e = TransverseOps.Expand(q.Ax, q.Grid.OmegaAbsolute, q.Profile);
                double worst = 0, fmax = s.FluenceIn.Max();
                for (int m = 0; m < s.M; m++)
                {
                    double f = 0; for (int i = 0; i < n; i++) f += e[m * n + i].Real * e[m * n + i].Real + e[m * n + i].Imaginary * e[m * n + i].Imaginary;
                    f *= p.Grid.DTime / n;
                    worst = Math.Max(worst, Math.Abs(f - s.FluenceIn[m]) / fmax);
                }
                double wIn = p.Profile.SecondMomentRadius().Wx, wOut = q.Profile.SecondMomentRadius().Wx;
                Console.WriteLine("  source " + samples + " sample(s): " + q.Profile.Omega.Length + " stored after the screen; max |F_reexpanded - F_in| / F_max = " + worst.ToString("G3") + "; w " + (wIn * 1e3).ToString("G8") + " -> " + (wOut * 1e3).ToString("G8") + " mm (" + (wOut / wIn - 1).ToString("G3") + "); spectralSamplingError " + values["spectralSamplingError"].ToString("G3"));
                Assert.True(q.Profile.Omega.Length >= PointwiseScreen.MinCollapseSamples, "at least the transverse default number of stored frequencies");
                Assert.Less(worst, 3e-3, samples + " sample(s): fluence of the collapsed profile");
                Assert.Close(wIn, wOut, 1e-3, 0, samples + " sample(s): second-moment radius of the collapsed profile");
                Assert.False(host.Warnings.Any(w => w.Contains("stored frequencies of the profile after the pointwise screen")), "no sampling warning at B0 = 1");
            }
        }

        /// <summary>A 31-layer quarter-wave mirror (H 2.3, L 1.45, 1030 nm; stop band about +-0.146 of the carrier).</summary>
        private static FilmStack Mirror31() => FilmStack.FromJson(O("incident", O("n", 1.0), "substrate", O("n", 1.45), "designWavelengthM", Lam,
            "layers", new JsonArray(Enumerable.Range(0, 31).Select(i => (JsonValue)(i % 2 == 0 ? O("n", 2.3, "name", "H", "qwot", 1.0) : O("n", 1.45, "name", "L", "qwot", 1.0))).ToArray())), null);

        [Test(Category = "coatings", Slow = true, Reference = "scaling invariance of the 1-D envelope equation (as KerrScreen_PointNearTheAxis_EqualsTheOneDimensionalRunAtItsIntensity): every grid point of a Level 1.5 screen equals the 1-D Level 1.5 run of its own field at an area of 1 m^2, also a point whose band lies outside the most loaded point's (spatial chirp: a Gaussian at 0.9 omega_0 on the axis, a ring at 1.1 omega_0)", Tolerance = "1e-12 of the point's peak field; the carrier change of the ring is about 1.7e-3 of its field")]
        public void LevelOneAndAHalf_OffAxisBand_KeepsItsCarrierChange()
        {
            var p0 = Go(Sys(Source(64)), Spec(O("shape", "gaussian", "centerWavelengthM", Lam, "durationFwhmS", 800e-15, "peakPowerW", 1e9), O("grid", O("auto", false, "n", 2048, "windowS", 4e-12), "physics", O("selfSteepening", false, "raman", false)))).Output;
            var g = p0.Grid; var B = p0.Profile.Basis; int n = g.N, M = B.M; double w0 = W(Lam);
            var om = g.OmegaAbsolute; int sh = (int)Math.Round(0.1 * w0 / (om[1] - om[0]));
            // A(omega): the input spectrum moved to 0.9 omega_0 (axis) plus twice it at 1.1 omega_0 (ring)
            var a = new Complex[n];
            for (int i = 0; i < n; i++) { int i1 = i + sh, i2 = i - sh; if (i1 < n) a[i] += p0.Ax[i1]; if (i2 >= 0) a[i] += 2 * p0.Ax[i2]; }
            double r1 = 1.5e-3, wr = 0.25e-3, nA = 0, nR = 0;
            var data = new Complex[M * 2];
            for (int m = 0; m < M; m++)
            {
                double r = B.Radius[m]; data[m * 2] = Math.Exp(-r * r / (W0 * W0)); data[m * 2 + 1] = Math.Exp(-(r - r1) * (r - r1) / (wr * wr));
                nA += B.Weights[m] * data[m * 2].Magnitude * data[m * 2].Magnitude; nR += B.Weights[m] * data[m * 2 + 1].Magnitude * data[m * 2 + 1].Magnitude;
            }
            for (int m = 0; m < M; m++) { data[m * 2] /= Math.Sqrt(nA); data[m * 2 + 1] /= Math.Sqrt(nR); }
            var prof = new TransverseProfile(B, new[] { w0 * (1 - 1e-3), w0 * (1 + 1e-3) }, data, "spatial chirp") { Exact = true, SampleWeights = new[] { 1.0, 4.0 } };
            var p = new PulseField(g, a, new Complex[n]) { Profile = prof };
            var st = Mirror31();
            var c = O("material", "H", "order", 3, "sigmaK", 3e-37, "neutralDensityM3", 2e28, "effectiveMass", 0.5, "collisionTimeS", 1e-15, "model", "level1.5");
            var seg = new CoatingNonlinearSegment { Stack = () => st, N2 = (JsonValue)0.0, Carriers = c, SelfSteepening = false, Key = "chirp-screen", Area = q => Tuple.Create(q.Profile.PeakIntensityAreaM2(), PointwiseScreen.ProfileAreaSource) };
            var host = Host(out _);
            var s = seg.RunPointwise(p, seg.Solve(p, host), host, null, 1, false);
            int ring = Enumerable.Range(0, M).OrderBy(m => Math.Abs(B.Radius[m] - r1)).First();
            // set-up: the ring's line lies outside the most loaded point's band widened by its width (the depth fields of that point alone)
            var (t0, t1) = CoatingNonlinearSegment.Band(s.Points[s.MostLoaded].SpectralIntensity());
            int peakBin = Array.IndexOf(om, om.OrderBy(x => Math.Abs(x - 1.1 * w0)).First());
            Assert.True(s.MostLoaded != ring && peakBin > t1 + (t1 - t0 + 1) + 2 * Math.Max(1, n / 64), "set-up: the ring's line (bin " + peakBin + ") is outside the most loaded point's widened band (" + t0 + "-" + t1 + ")");
            var e = TransverseOps.Expand(p.Ax, om, prof); var ain = new Complex[n]; Array.Copy(e, ring * n, ain, 0, n);
            var seg1 = new CoatingNonlinearSegment { Stack = () => st, N2 = (JsonValue)0.0, Carriers = c, SelfSteepening = false, Key = "chirp-1d", Area = q => Tuple.Create(1.0, "the point") };
            var r1d = seg1.Run(new PulseField(g, ain, new Complex[n]), Host(out _), null, 1, false, out _);
            double mx = 0, d = 0, change = 0;
            for (int i = 0; i < n; i++) { mx = Math.Max(mx, r1d.Ax[i].Magnitude); d = Math.Max(d, (r1d.Ax[i] - s.Points[ring].Ax[i]).Magnitude); change = Math.Max(change, (s.Points[ring].Ax[i] - ain[i]).Magnitude); }
            Console.WriteLine("  ring at r = " + (B.Radius[ring] * 1e3).ToString("G4") + " mm: carrier change " + (change / mx).ToString("G3") + " of its field; max |screen - 1-D| / max = " + (d / mx).ToString("G3"));
            Assert.Greater(change / mx, 1e-4, "the ring gets its carrier change");
            Assert.Less(d / mx, 1e-12, "the ring point = the 1-D Level 1.5 run of its field");
        }

        [Test(Category = "coatings", Reference = "paraxial optics: a phase -n k0 r^2 / (2 f) focuses at f in a medium of index n, so the Kerr screen B0 exp(-2 r^2 / w^2) of a face in transmission (the beam goes on in the substrate, n = 1.45) has f = n_sub k0 w^2 / (4 B0); in reflection the beam returns into the incident medium (n = 1)", Tolerance = "1e-9 relative against the reported kerrBRad and the input's second-moment radius")]
        public void KerrLensFocalLength_OfAFaceInTransmission_UsesTheSubstrateIndex()
        {
            var st = FilmStack.FromJson(O("incident", O("n", 1.0), "substrate", O("n", 1.45), "designWavelengthM", Lam, "layers", A(O("n", 1.2, "name", "H", "qwot", 1.0))), null);
            var p = Input(PeakFor(0.3), 128);
            double k0 = p.Grid.ReportOmega / C, w = p.Profile.SecondMomentRadius().Wx;
            foreach (bool transmission in new[] { true, false })
            {
                var seg = new CoatingNonlinearSegment { Stack = () => st, N2 = (JsonValue)1e-18, SelfSteepening = false, Transmission = transmission, Key = "face-" + transmission, Area = q => Tuple.Create(q.Profile.PeakIntensityAreaM2(), PointwiseScreen.ProfileAreaSource) };
                var host = Host(out var values);
                var q2 = seg.Run(p, host, Tight(), 1, true, out _);
                double b0 = values["kerrBRad"], n = transmission ? 1.45 : 1.0, expected = n * k0 * w * w / (4 * b0);
                Console.WriteLine("  " + (transmission ? "transmission" : "reflection") + ": B0 " + b0.ToString("G6") + " rad, f " + values["coatingKerrLensFocalLengthM"].ToString("G8") + " m, n k0 w^2 / (4 B0) = " + expected.ToString("G8") + " m");
                Assert.True(q2.Profile.Exact, "the pointwise screen ran");
                Assert.Close(expected, values["coatingKerrLensFocalLengthM"], 1e-9, 0, (transmission ? "transmission: n = n_substrate" : "reflection: n = n_incident"));
            }
        }

        [Test(Category = "transverse", Slow = true, Reference = "definition: the warnings of the pointwise screen do not depend on the thread schedule (the long-window warning of Level 1 carriers without a collision time, once per run, from the most loaded point)", Tolerance = "identical warnings, twice each at 1, 2 and 8 threads")]
        public void ScreenWarnings_AreTheSameForAnyThreadCount()
        {
            var c = O("material", "H", "order", 3, "sigmaK", 3e-37, "neutralDensityM3", 2e28, "effectiveMass", 0.5, "model", "level1", "leffM", 1e-6, "enhancement", 1.0, "layerIndex", 2.0);
            // a new run spec per run: the once-per-run warnings are kept per compiled run (one RunSpec object reused would state them once for all)
            RunSpec NewRun() => Spec(O("shape", "gaussian", "centerWavelengthM", Lam, "durationFwhmS", 100e-15, "peakPowerW", PeakFor(0.3)), O("grid", O("auto", false, "n", 4096, "windowS", 12e-12), "physics", O("selfSteepening", false, "raman", false)));
            int keep = ParallelismSettings.MaxDegreeOfParallelism;
            string first = null;
            try
            {
                foreach (int threads in new[] { 1, 2, 8, 1, 2, 8 })
                {
                    ParallelismSettings.MaxDegreeOfParallelism = threads;
                    var r = Go(Sys(Source(64), Coating(c)), NewRun());
                    var ws = r.Warnings.ToList();
                    string all = string.Join("\n", ws);
                    Assert.Equal(1, ws.Count(w => w.Contains("frequencyResolved is on, no collisionTimeS")), threads + " thread(s): the long-window warning once");
                    if (first == null) { first = all; Console.WriteLine("  " + ws.Count + " warning(s) on the coating"); }
                    else Assert.True(all == first, threads + " thread(s): the same warnings as with 1 thread");
                }
            }
            finally { ParallelismSettings.MaxDegreeOfParallelism = keep; }
        }

        [Test(Category = "transverse", Reference = "measurement (no reference value): the cost of the pointwise screen, M x the 1-D thin segment per bounce")]
        public void Cost_OfOneBounce_IsMeasured()
        {
            foreach (int pts in new[] { 64, 256 })
            {
                var p = Input(PeakFor(0.3), pts);
                var seg = Segment(N2L); var host = Host(out _);
                var sol = seg.Solve(p, host);
                seg.RunPointwise(p, sol, host, null, 1, true);
                var sw = Stopwatch.StartNew();
                var s = seg.RunPointwise(p, sol, host, null, 1, true); s.Collapse("c");
                double t = sw.Elapsed.TotalSeconds;
                var sw1 = Stopwatch.StartNew(); seg.Run(new PulseField(p.Grid, p.Ax, p.Ay), host, null, 1, true, out _); double t1 = sw1.Elapsed.TotalSeconds;
                Console.WriteLine("  " + pts + " points x " + p.Grid.N + " frequencies: " + t.ToString("G3") + " s per bounce (1-D: " + t1.ToString("G3") + " s), " + Environment.ProcessorCount + " threads");
                Assert.True(t > 0, "timed");
            }
        }
    }
}
