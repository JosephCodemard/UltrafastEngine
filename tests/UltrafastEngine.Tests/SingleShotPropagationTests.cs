// SingleShotPropagationTests.cs -- the single-shot cross-correlator with the crystal propagated by the chi(2) stepper
// ("model": "propagated", Instruments/SingleShotPropagation.cs; design rationale in docs/design/architecture.md).
// References: the thin-crystal limit is the third-order correlation of the analytic crossCorrelator; the undepleted plane-wave
// sum-frequency law F_3 = (w_3 G L)^2 integral F_T F_S dt / (cos a cos b) with G = d sqrt(2 / (eps0 c^3 n_T n_S n_3)); the depth rectangle
// L |dz_T - dz_S| / c of the analytic instrument for a thick crystal; Manley-Rowe photon balance.
using System;
using System.Linq;
using UltrafastEngine.Instruments;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Single-shot time-to-space cross-correlator: crossed beams propagated through the crystal")]
    public class SingleShotPropagationTests
    {
        private const double C = 299792458.0, Eps0 = 8.8541878128e-12, Lam = 1053e-9;

        private static InstrumentOutput Inst(RunResult r, string name) => r.Instruments.First(i => i.Name == name);
        private static double[] Arr(InstrumentOutput o, string suffix) => o.Arrays.First(a => a.Name == o.Name + "_" + suffix).Data;
        private static JsonObject Ss(params object[] kv)
        {
            var o = O("kind", "singleShotCorrelator", "name", "ss", "noise", false, "dynamicRangeDb", 200.0);
            for (int i = 0; i < kv.Length; i += 2) o.Set((string)kv[i], kv[i + 1] is double d ? (JsonValue)d : kv[i + 1] is int n ? (JsonValue)n : kv[i + 1] is bool b ? (JsonValue)b : kv[i + 1] is JsonValue j ? j : (JsonValue)(string)kv[i + 1]);
            return o;
        }
        private static JsonObject Grid(int n, double windowS) => O("auto", false, "n", n, "windowS", windowS);
        private static RunResult Run(JsonObject pulse, JsonObject grid, params JsonObject[] inst) => Go(Sys(), Spec(pulse, O("grid", grid, "instruments", A(inst.Cast<JsonValue>().ToArray()))));
        private static JsonObject PulseWithPrePulse(double energyJ)
        {
            var pu = Gauss(Lam, 100e-15, energyJ);
            pu.Set("pedestal", A(O("kind", "prePulse", "delayS", -500e-15, "relativeIntensity", 0.05)));
            return pu;
        }
        /// <summary>Pixel width W / points equal to the time step: the single-shot delays fall on the lags of the delay scan.</summary>
        private static double WidthForPixelDelay(JsonObject pulse, JsonObject grid, int points, double crossingDeg, out double dt)
        {
            var r0 = Run(pulse, grid, Ss("crystal", "BBO", "crossingAngleDeg", crossingDeg, "beamWidthM", 1e-3, "points", 8));
            dt = r0.Output.Grid.DTime;
            return points * dt / Inst(r0, "ss").Values.GetDouble("delayPerPositionSPerM", 0);
        }

        [Test(Category = "physics", Reference = "thin crystal, no depletion: the sum-frequency signal of the propagated crossed beams is the third-order correlation integral I(t) |E(t)^2|^2(t - tau) dt of the analytic crossCorrelator (pulse with a pre-pulse at -500 fs: asymmetric, so a flipped delay fails)", Tolerance = "1e-6 of the peak")]
        public void ThinCrystal_PropagatedTraceEqualsTheCrossCorrelator()
        {
            var pu = PulseWithPrePulse(1e-9); var grid = Grid(2048, 20e-12);
            int points = 201;
            double W = WidthForPixelDelay(pu, grid, points, 30, out double dt);
            var r = Run(pu, grid,
                Ss("model", "propagated", "crystal", "BBO", "crossingAngleDeg", 30.0, "beamWidthM", W, "crystalLengthM", 1e-7, "points", points, "samplesPerPixel", 1, "frequencyFactor", false),
                O("kind", "crossCorrelator", "name", "cc", "noise", false, "rangeS", new[] { -100 * dt, 100 * dt }, "stepS", dt, "dynamicRangeDb", 200.0));
            var ss = Inst(r, "ss"); var cc = Inst(r, "cc");
            var tS = Arr(ss, "delay_s"); var tC = Arr(cc, "delay_s"); var yS = Arr(ss, "signal_ideal"); var yC = Arr(cc, "signal_ideal");
            Assert.Equal(tC.Length, tS.Length, "same number of delays");
            double worst = 0;
            for (int k = 0; k < tS.Length; k++) { Assert.Close(tC[k], tS[k], 0, 1e-6 * dt, "delay " + k); worst = Math.Max(worst, Math.Abs(yS[k] - yC[k])); }
            Assert.Less(worst, 1e-6, "propagated trace = crossCorrelator trace (largest difference " + worst.ToString("G3") + ")");
            // the pre-pulse is on the negative side with about its relative intensity; its gate replica (e^2) on the positive side
            int iPre = Array.FindIndex(tS, t => Math.Abs(t + 500e-15) < 0.5 * dt), iPost = Array.FindIndex(tS, t => Math.Abs(t - 500e-15) < 0.5 * dt);
            Assert.Greater(yS[iPre], 10 * yS[iPost], "pre-pulse at -500 fs, its e^2 artefact at +500 fs");
        }

        [Test(Category = "physics", Reference = "undepleted plane-wave sum frequency of obliquely crossing beams: F_3 = (w_3 G L)^2 integral F_T(t) F_S(t) dt / (cos a cos b), G = d_eff sqrt(2 / (eps0 c^3 n_T n_S n_3)) (I = |A|^2 along each beam), F_j the power per overlap area, indices from the Sellmeier, written out in the test from the pulse", Tolerance = "1e-6")]
        public void ThinCrystal_SignalFluenceFollowsTheUndepletedLaw()
        {
            var pu = Gauss(Lam, 100e-15, 1e-9); var grid = Grid(2048, 20e-12);
            double L = 1e-7, W = 1e-3, H = 2e-3, d = 2.5e-12, eS = 3e-10;
            var r = Run(pu, grid, Ss("model", "propagated", "crystal", "BBO", "crossingAngleDeg", 30.0, "beamWidthM", W, "beamHeightM", H, "crystalLengthM", L,
                "points", 101, "samplesPerPixel", 1, "deffPmPerV", d * 1e12, "samplingEnergyJ", eS, "frequencyFactor", false));
            var ss = Inst(r, "ss"); var v = ss.Values;
            var a = r.Output.TemporalAx(); double dt = r.Output.Grid.DTime, area = W * H;
            // I_T = |A|^2 / area; I_S = |A^2|^2 scaled to the sampling energy over the same area
            double sumG = a.Sum(z => Math.Pow(z.Magnitude, 4)) * dt, overlap = 0;
            foreach (var z in a) { double p = z.Magnitude * z.Magnitude; overlap += (p / area) * (p * p * eS / sumG / area) * dt; }
            // indices from the BBO Sellmeier (ordinary), angles from the geometry (tested in SingleShotCorrelatorTests); the signal index is
            // the phase-matched |k_T + k_S| c / w_3; the fields carry the flux through the z plane, so the coupling gains 1 / sqrt(cos a cos b)
            var bbo = UltrafastEngine.Crystals.CrystalLibrary.Get("BBO");
            double wT = r.Output.Grid.OmegaCenter, w3 = 3 * wT;
            double Idx(double w) { var o = new double[1]; bbo.Nx.Evaluate(new[] { w }, o); return o[0]; }
            double nT = Idx(wT), nS = Idx(2 * wT);
            double ca = Math.Cos(v.GetDouble("angleToSignalPtDeg", 0) * Math.PI / 180), cb = Math.Cos(v.GetDouble("angleToSignalSamplingDeg", 0) * Math.PI / 180);
            double n3 = (nT * wT * ca + nS * 2 * wT * cb) / w3;
            Assert.Close(n3, v.GetDouble("indexSignal", 0), 1e-9, 0, "phase-matched signal index");
            double G = d * Math.Sqrt(2 / (Eps0 * C * C * C * nT * nS * n3));
            double expected = Math.Pow(w3 * G * L, 2) * overlap / (ca * cb);
            var e = Arr(ss, "signal_energy_j"); var tau = Arr(ss, "delay_s");
            int mid = 50; Assert.Close(0, tau[mid], 0, 1e-18, "centre pixel at zero delay");
            double pixel = W / 101;
            Assert.Close(expected, e[mid] / (pixel * H), 1e-6, 0, "signal fluence at zero delay");
            Assert.Close(e.Sum(), v.GetDouble("signalEnergyJ", 0), 1e-12, 0, "total = sum over pixels");
        }

        [Test(Category = "physics", Slow = true, Reference = "thick crystal: each column collects light from all depths, whose delay spans the walk L |dz_T - dz_S| / c, the geometric resolution of the analytic instrument (group indices; Ma et al. 2018 eq. (2) with dk_z/d omega); doubling the steps leaves the trace unchanged", Tolerance = "5 % (pixel 70 fs on a 1.9 ps rectangle); 1e-4 of the peak")]
        public void ThickCrystal_TraceWidthIsTheGeometricResolution_AndConvergesInSteps()
        {
            var pu = Gauss(Lam, 60e-15, 1e-9); var grid = Grid(1024, 12e-12);
            var common = new object[] { "crystal", "BBO", "crossingAngleDeg", 40.0, "beamWidthM", 1.2e-3, "crystalLengthM", 3e-3, "points", 64, "samplesPerPixel", 1 };
            var r = Run(pu, grid, Ss(common.Concat(new object[] { "model", "propagated" }).ToArray()), O("kind", "singleShotCorrelator", "name", "an", "noise", false, "dynamicRangeDb", 200.0,
                "crystal", "BBO", "crossingAngleDeg", 40.0, "beamWidthM", 1.2e-3, "crystalLengthM", 3e-3, "points", 64));
            var ss = Inst(r, "ss"); var an = Inst(r, "an");
            double dtau = an.Values.GetDouble("resolutionGeometricS", 0);
            Assert.Greater(dtau, 1.2e-12, "rectangle well above the pulse");
            Assert.Close(dtau, ss.Values.GetDouble("relativeWalkS", 0), 1e-3, 0, "the walk of the propagated model is the analytic resolution");
            Assert.Close(dtau, ss.Values.GetDouble("fwhmS", 0), 0.05, 0, "FWHM of the propagated trace");
            Assert.Close(an.Values.GetDouble("fwhmS", 0), ss.Values.GetDouble("fwhmS", 0), 0.05, 0, "FWHM of the analytic trace");
            // centring: the propagated rectangle sits where the analytic one does (the delay holds at mid-depth), within one pixel
            var tP = Arr(ss, "delay_s"); var yP = Arr(ss, "signal_ideal"); var yA = Arr(an, "signal_ideal");
            double cP = tP.Zip(yP, (t, y) => t * y).Sum() / yP.Sum(), cA = tP.Zip(yA, (t, y) => t * y).Sum() / yA.Sum();
            Assert.Close(cA, cP, 0, tP[1] - tP[0], "centroid of the propagated trace = analytic centroid");
            int steps = (int)ss.Values.GetDouble("steps", 0);
            var r2 = Run(pu, grid, Ss(common.Concat(new object[] { "model", "propagated", "steps", 2 * steps }).ToArray()));
            var y1 = Arr(ss, "signal_ideal"); var y2 = Arr(Inst(r2, "ss"), "signal_ideal");
            double worst = y1.Zip(y2, (p, q) => Math.Abs(p - q)).Max();
            Assert.Less(worst, 1e-4, "step doubling changes the trace by " + worst.ToString("G3"));
        }

        [Test(Category = "physics", Reference = "Manley-Rowe: in sum-frequency generation each signal photon takes one photon from each input; depletion keeps the signal below the undepleted law", Tolerance = "1e-5 photon balance (both inputs)")]
        public void StrongDrive_DepletesThePulse_AndConservesPhotons()
        {
            var pu = Gauss(Lam, 100e-15, 20e-6); var grid = Grid(1024, 10e-12);
            double W = 1e-3, L = 1e-3;
            JsonObject Dev(double len) => Ss("model", "propagated", "samplingPulse", "fundamental", "indexPt", 1.6, "indexSampling", 1.6, "crossingAngleDeg", 10.0,
                "beamWidthM", W, "crystalLengthM", len, "points", 21, "samplesPerPixel", 1);
            var thin = Inst(Run(pu, grid, Dev(L * 1e-4)), "ss"); var thick = Inst(Run(pu, grid, Dev(L)), "ss");
            double eta = thick.Values.GetDouble("conversionEfficiency", 0);
            Assert.Greater(eta, 0.05, "strong conversion");
            // undepleted: the signal grows as L^2
            double undepleted = thin.Values.GetDouble("signalEnergyJ", 0) * 1e8;
            Assert.Less(thick.Values.GetDouble("signalEnergyJ", 0), 0.9 * undepleted, "depletion below the L^2 law");
            Assert.Less(thick.Values.GetDouble("photonBalanceResidual", 1), 1e-5, "photons lost by the pulse = signal photons");
        }

        /// <summary>The strong-drive sum-frequency signal against an independent solver. Dispersion-free crystal (index 1.6, group index = index,
        /// signal index the phase-matched |k_T + k_S| c / w_3) and a symmetric crossing: the inputs and the signal then have the same group
        /// velocity along z and no depth walk-off, so each time sample of the centre column is an independent three-wave problem
        /// da_3/dz = i w_3 g a_T a_S, da_T/dz = i w_T g a_3 a_S*, da_S/dz = i w_S g a_3 a_T* (g = G / sqrt(cos a cos b), G = d_eff
        /// sqrt(2 / (eps0 c^3 n_T n_S n_3)), fields in sqrt(W / m^2)), which the test integrates with its own RK4 (4000 steps) on the pulse's
        /// time grid. The instrument's signal fluence at zero delay (ten percent or more of the photons converted) equals the integral
        /// of |a_3(L)|^2 over time; the same solver gives the depleted pulse energy.</summary>
        [Test(Category = "physics", Reference = "independent three-wave sum-frequency solver (RK4 on the coupled-amplitude equations, written out in the test), dispersion-free crystal with symmetric crossing", Tolerance = "1e-4 relative (signal fluence at zero delay, depleted energy)")]
        public void StrongDrive_SignalFluence_EqualsAnIndependentThreeWaveSolver()
        {
            var pu = Gauss(Lam, 100e-15, 20e-6); var grid = Grid(1024, 10e-12);
            double W = 1e-3, H = 1e-3, L = 1e-3, d = 2.0e-12, eS = 20e-6;
            var r = Run(pu, grid, Ss("model", "propagated", "samplingPulse", "fundamental", "indexPt", 1.6, "indexSampling", 1.6, "crossingAngleDeg", 10.0,
                "beamWidthM", W, "beamHeightM", H, "crystalLengthM", L, "points", 21, "samplesPerPixel", 1, "deffPmPerV", d * 1e12, "samplingEnergyJ", eS, "steps", 4000, "frequencyFactor", false));
            var ss = Inst(r, "ss"); var v = ss.Values;
            double aT = v.GetDouble("angleToSignalPtDeg", 0) * Math.PI / 180, aS = v.GetDouble("angleToSignalSamplingDeg", 0) * Math.PI / 180;
            Assert.Close(aT, aS, 1e-9, 0, "symmetric crossing");
            double ca = Math.Cos(aT), cb = Math.Cos(aS);
            var a = r.Output.TemporalAx(); double dt = r.Output.Grid.DTime, area = W * H, wT = r.Output.Grid.OmegaCenter, wS = wT, w3 = wT + wS;
            double nT = 1.6, nS = 1.6, n3 = (nT * wT * ca + nS * wS * cb) / w3;
            double g = d * Math.Sqrt(2 / (Eps0 * C * C * C * nT * nS * n3)) / Math.Sqrt(ca * cb);
            double eA = a.Sum(z => z.Magnitude * z.Magnitude) * dt;
            int steps = 4000; double h = L / steps, fluence = 0, eT = 0, eSrem = 0;
            foreach (var z in a)
            {
                var y = new System.Numerics.Complex[] { z / Math.Sqrt(area), z * Math.Sqrt(eS / eA) / Math.Sqrt(area), 0 };   // a_T, a_S, a_3
                System.Numerics.Complex[] F(System.Numerics.Complex[] u) => new[] { System.Numerics.Complex.ImaginaryOne * wT * g * u[2] * System.Numerics.Complex.Conjugate(u[1]),
                    System.Numerics.Complex.ImaginaryOne * wS * g * u[2] * System.Numerics.Complex.Conjugate(u[0]), System.Numerics.Complex.ImaginaryOne * w3 * g * u[0] * u[1] };
                for (int k = 0; k < steps; k++)
                {
                    System.Numerics.Complex[] Add(System.Numerics.Complex[] p, System.Numerics.Complex[] q, double f) => new[] { p[0] + f * q[0], p[1] + f * q[1], p[2] + f * q[2] };
                    var k1 = F(y); var k2 = F(Add(y, k1, h / 2)); var k3 = F(Add(y, k2, h / 2)); var k4 = F(Add(y, k3, h));
                    for (int m = 0; m < 3; m++) y[m] += h / 6 * (k1[m] + 2 * k2[m] + 2 * k3[m] + k4[m]);
                }
                fluence += y[2].Magnitude * y[2].Magnitude * dt; eT += y[0].Magnitude * y[0].Magnitude * dt * area; eSrem += y[1].Magnitude * y[1].Magnitude * dt * area;
            }
            double e0 = a.Sum(z => z.Magnitude * z.Magnitude) * dt;
            Assert.Greater(1 - eT / e0, 0.1, "strong drive: more than 10 % of the pulse photons converted");
            var e = Arr(ss, "signal_energy_j"); var tau = Arr(ss, "delay_s");
            int mid = 10; Assert.Close(0, tau[mid], 0, 1e-18, "centre pixel at zero delay");
            double pixel = W / 21;
            Assert.Close(fluence, e[mid] / (pixel * H), 1e-4, 0, "signal fluence at zero delay");
        }

        private static double ProfileX(double x, double rxT, double rxS) => Math.Exp(-2 * x * x * (1 / (rxT * rxT) + 1 / (rxS * rxS)));

        [Test(Category = "physics", Reference = "thin crystal, no depletion, Gaussian beams F_j = E_j f_j / integral f_j: the signal of a pixel is the flat-top law (w_3 G L)^2 integral F_T F_S dt / (cos a cos b) times integral c_T c_S dy, c = f W H / integral f (closed Gaussian integrals written out in the test); the analytic trace takes the same factor integral c_T c_S dy / H", Tolerance = "1e-6")]
        public void GaussianBeams_ThinCrystalSignalFollowsTheProfiles()
        {
            var pu = Gauss(Lam, 100e-15, 1e-9); var grid = Grid(2048, 20e-12);
            double L = 1e-7, W = 1e-3, H = 2e-3, d = 2.5e-12, eS = 3e-10, rxT = 4e-4, ryT = 5e-4, rxS = 6e-4, ryS = 3e-4;
            int points = 101; double pixel = W / points;
            var common = new object[] { "model", "propagated", "crystal", "BBO", "crossingAngleDeg", 30.0, "beamWidthM", W, "beamHeightM", H, "crystalLengthM", L,
                "points", points, "samplesPerPixel", 1, "deffPmPerV", d * 1e12, "samplingEnergyJ", eS, "frequencyFactor", false };
            var profiles = new object[] { "beamProfile", O("kind", "gaussian", "radiusXM", rxT, "radiusYM", ryT), "samplingBeamProfile", O("kind", "gaussian", "radiusXM", rxS, "radiusYM", ryS) };
            var r = Run(pu, grid, Ss(common.Concat(profiles).ToArray()));
            var flat = Run(pu, grid, Ss(common));
            var v = Inst(r, "ss").Values;
            var a = r.Output.TemporalAx(); double dt = r.Output.Grid.DTime, area = W * H;
            double sumG = a.Sum(z => Math.Pow(z.Magnitude, 4)) * dt, overlap = 0;
            foreach (var z in a) { double p = z.Magnitude * z.Magnitude; overlap += (p / area) * (p * p * eS / sumG / area) * dt; }
            var bbo = UltrafastEngine.Crystals.CrystalLibrary.Get("BBO");
            double wT = r.Output.Grid.OmegaCenter, w3 = 3 * wT;
            double Idx(double w) { var o = new double[1]; bbo.Nx.Evaluate(new[] { w }, o); return o[0]; }
            double nT = Idx(wT), nS = Idx(2 * wT);
            double ca = Math.Cos(v.GetDouble("angleToSignalPtDeg", 0) * Math.PI / 180), cb = Math.Cos(v.GetDouble("angleToSignalSamplingDeg", 0) * Math.PI / 180);
            double n3 = (nT * wT * ca + nS * 2 * wT * cb) / w3;
            double G = d * Math.Sqrt(2 / (Eps0 * C * C * C * nT * nS * n3));
            double law = Math.Pow(w3 * G * L, 2) * overlap / (ca * cb);
            double peakT = area / (Math.PI * rxT * ryT / 2), peakS = area / (Math.PI * rxS * ryS / 2);
            double yInt = peakT * peakS * Math.Sqrt(Math.PI / (2 * (1 / (ryT * ryT) + 1 / (ryS * ryS))));   // integral c_T c_S dy at x = 0
            var e = Arr(Inst(r, "ss"), "signal_energy_j"); var ef = Arr(Inst(flat, "ss"), "signal_energy_j");
            Assert.Close(law * yInt, e[50] / pixel, 1e-6, 0, "signal per unit width at the centre");
            int checkedPixels = 0;
            for (int k = 0; k < points; k++)
            {
                if (ef[k] < 1e-3 * ef[50]) continue;
                double x = -W / 2 + (k + 0.5) * pixel; checkedPixels++;
                Assert.Close(ef[k] * yInt / H * ProfileX(x, rxT, rxS), e[k], 1e-6, 0, "pixel " + k);
            }
            Assert.Greater(checkedPixels, 5, "several pixels checked");
            // analytic model: the mean of the factor over each pixel
            var an = new object[] { "crystal", "BBO", "crossingAngleDeg", 30.0, "beamWidthM", W, "beamHeightM", H, "points", points };
            var y0 = Arr(Inst(Run(pu, grid, Ss(an)), "ss"), "signal_raw"); var y1 = Arr(Inst(Run(pu, grid, Ss(an.Concat(profiles).ToArray())), "ss"), "signal_raw");
            for (int k = 45; k < 56; k++)
            {
                double mean = 0; int m = 4000;
                for (int j = 0; j < m; j++) mean += ProfileX(-W / 2 + (k + (j + 0.5) / m) * pixel, rxT, rxS) / m;
                Assert.Close(y0[k] * yInt / H * mean, y1[k], 1e-6, 0, "analytic pixel " + k);
            }
        }

        [Test(Category = "physics", Reference = "the fluence E f / integral f of each profile holds the pulse energy over the plane (integral f computed here by the trapezoidal rule)", Tolerance = "1e-12")]
        public void BeamProfiles_HoldThePulseEnergy()
        {
            foreach (var (kind, order) in new[] { ("gaussian", 1), ("superGaussian", 4), ("superGaussian", 2) })
            {
                var o = O("kind", "singleShotCorrelator", "p", O("kind", kind, "radiusXM", 4e-4, "radiusYM", 7e-4, "order", order));
                var p = SingleShotProfile.Parse(o, "p", 1, 1);
                int m = 400; double hx = 4 * 4e-4, hy = 4 * 7e-4, dx = 2 * hx / m, dy = 2 * hy / m, sum = 0;
                for (int i = 0; i <= m; i++)
                    for (int j = 0; j <= m; j++) sum += p.Value(-hx + i * dx, -hy + j * dy);
                Assert.Close(1.0, sum * dx * dy / p.Integral, 1e-12, 0, kind + " of order " + order);
            }
        }

        [Test(Category = "physics", Reference = "a flat top given explicitly over W x H is the default beam", Tolerance = "1e-12")]
        public void ExplicitFlatTopProfile_EqualsTheDefault()
        {
            var pu = Gauss(Lam, 100e-15, 1e-9); var grid = Grid(1024, 10e-12);
            var common = new object[] { "model", "propagated", "crystal", "BBO", "crossingAngleDeg", 30.0, "beamWidthM", 1e-3, "crystalLengthM", 1e-4, "points", 16, "samplesPerPixel", 2 };
            var a = Arr(Inst(Run(pu, grid, Ss(common)), "ss"), "signal_energy_j");
            var b = Arr(Inst(Run(pu, grid, Ss(common.Concat(new object[] { "beamProfile", O("kind", "flatTop") }).ToArray())), "ss"), "signal_energy_j");
            for (int k = 0; k < a.Length; k++) Assert.Close(a[k], b[k], 1e-12, 0, "pixel " + k);
        }

        private const double Lam1064 = 1064e-9;

        private static JsonObject TypeOne(params object[] extra)
            => Ss(new object[] { "model", "propagated", "crystal", "BBO", "phaseMatchingType", "I", "crossingAngleDeg", 0.1, "beamWidthM", 2e-3, "points", 5, "samplesPerPixel", 1, "deffPmPerV", 2.0 }.Concat(extra).ToArray());

        [Test(Category = "physics", Reference = "BBO type I third harmonic of 1064 nm: theta = 31.3 deg (Dmitriev, Handbook of Nonlinear Optical Crystals); the extraordinary signal index from the index ellipsoid 1/n^2 = cos^2 theta / no^2 + sin^2 theta / ne^2", Tolerance = "0.3 deg; 1e-12")]
        public void PhaseMatchingTypeOne_FindsTheCutAndTheExtraordinaryIndex()
        {
            var r = Run(Gauss(Lam1064, 2e-12, 1e-9), Grid(1024, 40e-12), TypeOne("crystalLengthM", 1e-4));
            var v = Inst(r, "ss").Values;
            double theta = v.GetDouble("thetaDeg", 0);
            Assert.Close(31.3, theta, 0, 0.3, "cut");
            Assert.Less(Math.Abs(v.GetDouble("deltaKPerM", 1e9)) * 1e-4, 1e-6, "phase matched at the carriers");
            var bbo = UltrafastEngine.Crystals.CrystalLibrary.Get("BBO");
            double w3 = 3 * r.Output.Grid.OmegaCenter;
            double Idx(UltrafastEngine.Models.IRefractiveIndex n) { var o = new double[1]; n.Evaluate(new[] { w3 }, o); return o[0]; }
            double no = Idx(bbo.Nx), ne = Idx(bbo.Nz), c = Math.Cos(theta * Math.PI / 180), s = Math.Sin(theta * Math.PI / 180);
            Assert.Close(1 / Math.Sqrt(c * c / (no * no) + s * s / (ne * ne)), v.GetDouble("indexSignal", 0), 1e-12, 0, "extraordinary signal index");
        }

        [Test(Category = "physics", Reference = "thin undepleted sum frequency of a cut detuned from phase matching: signal energy times sinc^2(dk L / 2) n_3(tuned) / n_3(detuned) (G^2 is proportional to 1 / n_3; n_3 extraordinary, from the index ellipsoid; the ordinary inputs do not change with the cut), dk from the three-wave geometry (ThreeWave); d_eff given, pulses of 10 ps so that the group-velocity walk (second order in walk over pulse width) is negligible", Tolerance = "1e-3")]
        public void DetunedCut_ReducesTheSignalBySincSquared()
        {
            var pu = Gauss(Lam1064, 10e-12, 1e-9); var grid = Grid(1024, 200e-12); double L = 2e-4;
            var tuned = Inst(Run(pu, grid, TypeOne("crystalLengthM", L)), "ss");
            double theta = tuned.Values.GetDouble("thetaDeg", 0), phi = tuned.Values.GetDouble("phiDeg", 0), detuned = theta + 0.23;
            var r = Run(pu, grid, TypeOne("crystalLengthM", L, "thetaDeg", detuned, "phiDeg", phi));
            var off = Inst(r, "ss");
            double wT = r.Output.Grid.OmegaCenter;
            var tw = new UltrafastEngine.Crystals.ThreeWave
            {
                Crystal = UltrafastEngine.Crystals.CrystalLibrary.Get("BBO"), Process = "sfg", ThetaRad = detuned * Math.PI / 180, PhiRad = phi * Math.PI / 180,
                NoncollinearRad = 0.1 * Math.PI / 180, ReferenceWave = 1
            };
            double x = tw.At(wT, 2 * wT).DeltaK * L / 2;
            Assert.Greater(Math.Abs(x), 0.5, "well detuned");
            var bbo = tw.Crystal;
            double Idx(UltrafastEngine.Models.IRefractiveIndex n) { var o = new double[1]; n.Evaluate(new[] { 3 * wT }, o); return o[0]; }
            double N3(double deg) => Ellipsoid(Idx(bbo.Nx), Idx(bbo.Nz), deg);
            double expected = Math.Pow(Math.Sin(x) / x, 2) * N3(theta) / N3(detuned);
            Assert.Close(expected, off.Values.GetDouble("signalEnergyJ", 0) / tuned.Values.GetDouble("signalEnergyJ", 1), 1e-3, 0, "sinc^2(dk L / 2) n3 / n3' = " + expected.ToString("G4"));
        }

        private static double Ellipsoid(double no, double ne, double thetaDeg)
        {
            double c = Math.Cos(thetaDeg * Math.PI / 180), s = Math.Sin(thetaDeg * Math.PI / 180);
            return 1 / Math.Sqrt(c * c / (no * no) + s * s / (ne * ne));
        }

        // Born (undepleted) solution of the collinear sum frequency: A_3(W) ~ sum_W1 A_T(W1) A_S(W - W1) exp(-i L (v_T W1 + v_S W2) / 2)
        // int_0^L exp(i dk(W1, W2) z) dz, with v the walk of each input against the signal and W2 = W - W1. The exponential is the delay that
        // puts the inputs on top of each other at mid-depth. To first order dk = dk0 + v_T W1 + v_S W2, so the spectrum is moved towards the
        // frequencies where dk = 0: with v_T, v_S < 0 (signal slowest) a positive dk0 moves it up.
        [Test(Category = "physics", Reference = "undepleted (first-order Born) sum frequency of short pulses at a detuned cut: the signal spectrum centroid moves towards the phase-matched frequency, sign(shift) = sign(-dk0 / (v_T + v_S)), and equals the integral over the two input spectra with the BBO dispersion", Tolerance = "1e-3 of the shift (fixed-step integration)")]
        public void DetunedCut_ShortPulse_MovesTheSignalSpectrumTowardsPhaseMatching()
        {
            const double L = 2e-4, fwhm = 100e-15;
            double wT = 2 * Math.PI * C / Lam1064, wS = 2 * wT, w3 = wT + wS;
            var bbo = UltrafastEngine.Crystals.CrystalLibrary.Get("BBO");
            double Idx(UltrafastEngine.Models.IRefractiveIndex n, double w) { var o = new double[1]; n.Evaluate(new[] { w }, o); return o[0]; }
            double No(double w) => Idx(bbo.Nx, w);
            var tw = new UltrafastEngine.Crystals.ThreeWave { Crystal = bbo, Process = "sfg", PhiRad = Math.PI / 2, NoncollinearRad = 0, ReferenceWave = 1 };
            double K3(double w, double deg) => Ellipsoid(Idx(bbo.Nx, w), Idx(bbo.Nz, w), deg) * w / C;
            // the collinear type I cut from the ellipsoid: k_o(w_T) + k_o(w_S) = k_e(w_3, theta)
            double lo = 10, hi = 60, kSum = (No(wT) * wT + No(wS) * wS) / C;
            for (int it = 0; it < 60; it++) { double mid = 0.5 * (lo + hi); if (K3(w3, mid) > kSum) lo = mid; else hi = mid; }
            double theta = 0.5 * (lo + hi);

            var g = UltrafastEngine.Pulses.FrequencyGrid.Create(1024, 4e-15, wT);
            var a = new System.Numerics.Complex[g.N];
            for (int i = 0; i < g.N; i++) a[i] = Math.Exp(-2 * Math.Log(2) * Math.Pow(g.Time[i] / fwhm, 2));
            double Spec(double om) => Math.Exp(-om * om * fwhm * fwhm / (8 * Math.Log(2)));

            (double Model, double Born, double Sign) Centroid(double deg)
            {
                tw.ThetaRad = deg * Math.PI / 180;
                double dk0 = tw.At(wT, wS).DeltaK;
                Assert.Close(kSum - K3(w3, deg), dk0, 0, 1e-6, "dk0 = k_T + k_S - k_3");
                var r = SingleShotPropagation.Run(new SingleShotPropagation.Setup
                {
                    Grid = g, PtTime = a, SamplingTime = a, OmegaT = wT, OmegaS = wS, SamplingEnergyJ = 1e-15,
                    IndexT = No, IndexS = No, IndexSignal = w => K3(w, deg) * C / w, SignalIndexGiven = true, DeltaK0 = dk0,
                    AngleTRad = 0, AngleSRad = 0, LengthM = L, DeffMPerV = 2e-12, AreaM2 = 1e-6, FrequencyFactor = false, KeepSpectra = true
                }, new[] { 0.0 });
                var sp = r.SignalSpectra[0]; var om = r.SignalGrid.OmegaOffset;
                double model = 0, norm = 0;
                for (int i = 0; i < sp.Length; i++) { model += om[i] * sp[i]; norm += sp[i]; }
                model /= norm;
                // Born integral on its own frequency mesh
                double h = 5e11, dw = 1e11, vT, vS;
                vT = (No(wT + dw) * (wT + dw) - No(wT - dw) * (wT - dw) - (K3(w3 + dw, deg) - K3(w3 - dw, deg)) * C) / (2 * dw * C);
                vS = (No(wS + dw) * (wS + dw) - No(wS - dw) * (wS - dw) - (K3(w3 + dw, deg) - K3(w3 - dw, deg)) * C) / (2 * dw * C);
                double num = 0, den = 0;
                for (int i = -300; i <= 300; i++)
                {
                    double W = i * h; var sum = System.Numerics.Complex.Zero;
                    for (int j = -300; j <= 300; j++)
                    {
                        double w1 = j * h, w2 = W - w1;
                        double dk = No(wT + w1) * (wT + w1) / C + No(wS + w2) * (wS + w2) / C - K3(w3 + W, deg);
                        double x = 0.5 * dk * L, sinc = Math.Abs(x) < 1e-8 ? 1 : Math.Sin(x) / x;
                        sum += System.Numerics.Complex.FromPolarCoordinates(Spec(w1) * Spec(w2), x - 0.5 * L * (vT * w1 + vS * w2)) * sinc;
                    }
                    double p = sum.Real * sum.Real + sum.Imaginary * sum.Imaginary;
                    num += W * p; den += p;
                }
                Assert.True(vT < 0 && vS < 0, "the signal is the slowest wave");
                return (model, num / den, Math.Sign(-dk0 / (vT + vS)));
            }

            var up = Centroid(theta + 0.23); var down = Centroid(theta - 0.23); var tuned = Centroid(theta);
            foreach (var (c, name) in new[] { (up, "theta + 0.23 deg"), (down, "theta - 0.23 deg") })
            {
                double shift = c.Model - tuned.Model;
                Assert.Greater(c.Sign * shift, 1e11, name + ": shift towards phase matching, " + shift.ToString("G3") + " rad/s");
                Assert.Close(c.Born - tuned.Born, shift, 1e-3, 0, name + ": shift equals the Born integral");
            }
            Assert.Less(up.Sign * down.Sign, 0, "opposite detunings, opposite shifts");
        }

        [Test(Category = "physics", Reference = "phaseMatchingType none is the default: ordinary index for all three waves", Tolerance = "exact")]
        public void PhaseMatchingNone_IsTheDefault()
        {
            var pu = Gauss(Lam, 100e-15, 1e-9); var grid = Grid(1024, 10e-12);
            var common = new object[] { "model", "propagated", "crystal", "BBO", "crossingAngleDeg", 30.0, "beamWidthM", 1e-3, "crystalLengthM", 1e-4, "points", 16, "samplesPerPixel", 1 };
            var a = Arr(Inst(Run(pu, grid, Ss(common)), "ss"), "signal_energy_j");
            var b = Arr(Inst(Run(pu, grid, Ss(common.Concat(new object[] { "phaseMatchingType", "none" }).ToArray())), "ss"), "signal_energy_j");
            for (int k = 0; k < a.Length; k++) Assert.Close(a[k], b[k], 0, 0, "pixel " + k);
        }

        [Test(Category = "physics", Reference = "the (1 + Omega / w_3) factor of the coupling multiplies each component of a thin, undepleted signal by w / w_3 in amplitude: the ratio of the signal spectra with and without it is (w / w_3)^2", Tolerance = "1e-6")]
        public void FrequencyFactor_ScalesTheThinSignalSpectrumByOmegaOverCarrierSquared()
        {
            var g = UltrafastEngine.Pulses.FrequencyGrid.Create(1024, 2e-15, 2 * Math.PI * C / Lam);
            var a = new System.Numerics.Complex[g.N];
            for (int i = 0; i < g.N; i++) a[i] = 1e3 * Math.Exp(-2 * Math.Log(2) * Math.Pow(g.Time[i] / 15e-15, 2));
            SingleShotPropagation.Result Go3(bool factor) => SingleShotPropagation.Run(new SingleShotPropagation.Setup
            {
                Grid = g, PtTime = a, SamplingTime = a, OmegaT = g.CarrierOmega, OmegaS = g.CarrierOmega, SamplingEnergyJ = 1e-12,
                IndexT = w => 1.6, IndexS = w => 1.6, IndexSignal = w => 1.6, AngleTRad = 0.1, AngleSRad = 0.1, LengthM = 1e-7, DeffMPerV = 2e-12, AreaM2 = 1e-6,
                FrequencyFactor = factor, KeepSpectra = true
            }, new[] { 0.0 });
            var on = Go3(true); var off = Go3(false);
            var s0 = off.SignalSpectra[0]; var s1 = on.SignalSpectra[0]; double peak = s0.Max(), w3 = 2 * g.CarrierOmega, widest = 0;
            for (int i = 0; i < s0.Length; i++)
            {
                if (s0[i] < 1e-6 * peak) continue;
                double w = on.SignalGrid.OmegaAbsolute[i];
                widest = Math.Max(widest, Math.Abs(w / w3 - 1));
                Assert.Close(Math.Pow(w / w3, 2), s1[i] / s0[i], 1e-6, 0, "bin " + i);
            }
            Assert.Greater(widest, 0.05, "a broad enough spectrum for the factor to matter");
        }
    }
}
