// SingleShotPropagationTests.cs -- the single-shot cross-correlator with the crystal propagated by the chi(2) stepper
// ("model": "propagated", Instruments/SingleShotPropagation.cs; design note docs/design/notes/s1-single-shot-propagated.md).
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
            for (int i = 0; i < kv.Length; i += 2) o.Set((string)kv[i], kv[i + 1] is double d ? (JsonValue)d : kv[i + 1] is int n ? (JsonValue)n : (JsonValue)(string)kv[i + 1]);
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
                Ss("model", "propagated", "crystal", "BBO", "crossingAngleDeg", 30.0, "beamWidthM", W, "crystalLengthM", 1e-7, "points", points, "samplesPerPixel", 1),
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
                "points", 101, "samplesPerPixel", 1, "deffPmPerV", d * 1e12, "samplingEnergyJ", eS));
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
                "beamWidthM", W, "beamHeightM", H, "crystalLengthM", L, "points", 21, "samplesPerPixel", 1, "deffPmPerV", d * 1e12, "samplingEnergyJ", eS, "steps", 4000));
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
    }
}
