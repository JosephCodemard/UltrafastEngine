// NoncollinearOpaTests.cs -- non-collinear OPA and DFG, with the angle stated or taken from the arms' tilts.
// A NOPA in a Branched system: the pump arrives on a tilted arm, the seed from a virtual input on the crystal's signal port.
// Checks: the lab tilts of signal, idler and pump conserve transverse momentum; the plane-wave parametric gain with a
// non-collinear mismatch (Cerullo & De Silvestri 2003); the arms, externalAngleDeg and noncollinearDeg give the same cut;
// Manley-Rowe in DFG; Sequential and Branched forms of one crystal agree.

using System;
using System.Linq;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Non-collinear OPA and DFG: angle from the arms, output tilts, parametric gain")]
    public class NoncollinearOpaTests
    {
        private const double C = 299792458.0, Eps0 = 8.8541878128e-12, Hbar = 1.054571817e-34;

        /// <summary>A Branched NOPA: the run's pulse is the 515 nm pump, on an arm tilted by <paramref name="tiltRad"/>; the 800 nm seed is a
        /// virtual input on the crystal's signal port, along the lab axis.</summary>
        private static SystemDescription Nopa(double tiltRad, JsonObject interaction = null, string process = "opa", string output = "signal", double lengthM = 1e-3)
        {
            var x = O("id", "nopa", "type", "crystal", "crystal", "BBO", "lengthM", lengthM, "cut", "auto", "chi3", false,
                "interaction", interaction ?? O("process", process, "type", "I"), "mainRole", "pump", "output", output,
                "beam", O("kind", "gaussian", "w0M", 300e-6),
                "aux", A(O("role", "signal", "fromPort", true, "beam", O("kind", "gaussian", "radiusM", 300e-6))),
                "inputs", O("signal", O("pulse", Gauss(800e-9, 1e-12, 1e-9), "delayS", 0.0)));
            string other = output == "signal" ? "idler" : "signal";
            x.Set("next", O("out", "end", other, "virtual", "pump", "virtual"));
            var s = Sys(O("id", "arm", "type", "delay", "delayS", 0.0, "tiltXRad", tiltRad, "next", "nopa"), x);
            s.Topology = SystemGraph.Branched;
            return s;
        }

        private static Specs.RunSpec PumpRun() => Spec(Gauss(515e-9, 1e-12, 50e-6));

        [Test(Category = "physics", Reference = "transverse momentum at the exit face: w_p sin t_p = w_s sin t_s + w_i sin t_i", Tolerance = "1e-6")]
        public void Nopa_OutputTilts_ConserveTransverseMomentum()
        {
            double tilt = 4 * Math.PI / 180;
            var v = Go(Nopa(tilt), PumpRun()).Records.First(r => r.Id == "nopa").Values;
            double D(string k) => v[k] * Math.PI / 180;
            double ws = 2 * Math.PI * C / v["wavelengthM_signal"], wi = 2 * Math.PI * C / v["wavelengthM_idler"], wp = 2 * Math.PI * C / v["wavelengthM_pump"];
            Assert.Close(wp, ws + wi, 1e-12, 0, "carriers");
            Assert.Close(0.0, v["outputTiltDeg_signal"], 0, 1e-12, "the seed keeps the lab axis");
            Assert.Close(4.0, v["outputTiltDeg_pump"], 1e-9, 0, "the pump keeps its arm's direction");
            Assert.Close(4.0, v["externalAngleDeg"], 1e-9, 0, "the arms set the angle");
            // the idler's tilt is Snell's of its internal direction; momentum balance is the check
            Assert.Close(wp * Math.Sin(D("outputTiltDeg_pump")), ws * Math.Sin(D("outputTiltDeg_signal")) + wi * Math.Sin(D("outputTiltDeg_idler")), 1e-6, 0, "transverse momentum");
            Assert.Greater(v["outputTiltDeg_idler"], v["outputTiltDeg_pump"], "the idler leaves on the pump's side, beyond it");
            Assert.Greater(v["angleToSignalDeg_idler"], v["angleToSignalDeg_pump"], "and inside, too");
        }

        // ------------------------------------------------------------------------------------------ plane-wave gain

        private const double NIdeal = 1.7, NoIdeal = 1.8, DIdeal = 2e-12;

        /// <summary>A dispersion-free uniaxial crystal (Chi2Tests): type 0 eee, phase matched collinearly at every wavelength, so a
        /// non-collinear angle gives a known mismatch.</summary>
        private static JsonObject Ideal() => O("name", "ideal", "no", O("kind", "constant", "value", NoIdeal), "ne", O("kind", "constant", "value", NIdeal),
            "deffPmPerV", DIdeal * 1e12, "n2", 0.0);

        private static double PeakPower(double e, double fwhm) => e * Math.Sqrt(4 * Math.Log(2) / Math.PI) / fwhm;

        private static double PulseAverage(Func<double, double> f, double p0, double fwhm)
        {
            double s = 0, sw = 0; int n = 20001; double t0 = 3 * fwhm, dt = 2 * t0 / (n - 1);
            for (int i = 0; i < n; i++) { double t = -t0 + i * dt, p = p0 * Math.Exp(-4 * Math.Log(2) * t * t / (fwhm * fwhm)); s += p * f(p); sw += p; }
            return s / sw;
        }

        /// <summary>Extraordinary index of the ideal crystal at polar angle theta.</summary>
        private static double Ne(double theta) => 1 / Math.Sqrt(Math.Pow(Math.Cos(theta) / NoIdeal, 2) + Math.Pow(Math.Sin(theta) / NIdeal, 2));

        [Test(Category = "physics", Reference = "Cerullo & De Silvestri, Rev. Sci. Instrum. 74, 1 (2003): G = 1 + (Gamma/g)^2 sinh^2(g L), g^2 = Gamma^2 - (dk/2)^2", Tolerance = "2 %")]
        public void Nopa_PlaneWaveGain_FollowsTheMismatchedParametricGain()
        {
            double w = 100e-6, L = 5e-3, ep = 1e-6, es = 1e-15, fwhm = 1e-12, alphaDeg = 0.4;
            var el = O("id", "opa", "type", "crystal", "crystal", Ideal(), "lengthM", L, "cut", O("thetaDeg", 90, "phiDeg", 0),
                "interaction", O("process", "opa", "type", "0", "noncollinearDeg", alphaDeg), "overlap", O("model", "planeWave", "radiusM", w), "chi3", false,
                "aux", A(O("role", "pump", "pulse", Gauss(1030e-9, fwhm, ep), "beam", O("kind", "gaussian", "radiusM", w), "delayS", 0.0)), "output", "signal");
            var v = Go(Sys(el), Spec(Gauss(1550e-9, fwhm, es), O("physics", O("selfSteepening", false)))).Records[0].Values;
            // the mismatch of the crossed geometry: k_s + sqrt(k_i^2 - (k_p sin a)^2) - k_p cos a, with the e index of each direction
            double ws = 2 * Math.PI * C / 1550e-9, wp = 2 * Math.PI * C / 1030e-9, wi = wp - ws, a = alphaDeg * Math.PI / 180, th = Math.PI / 2;
            double kp = Ne(th + a) * wp / C, ks = Ne(th) * ws / C, b = 0, ki = 0;
            for (int it = 0; it < 20; it++) { ki = Ne(th + b) * wi / C; b = Math.Asin(kp * Math.Sin(a) / ki); }
            double dk = ks + Math.Sqrt(ki * ki - Math.Pow(kp * Math.Sin(a), 2)) - kp * Math.Cos(a);
            Assert.Greater(Math.Abs(dk) * L, 1.5, "the mismatch matters");
            Assert.Close(dk, v["deltaK0PerM"], 2e-3, 0, "mismatch (carriers snapped to the grid)");
            double gamma = DIdeal * Math.Sqrt(2 / (Eps0 * Math.Pow(C, 3) * Math.Pow(NIdeal, 3))) * Math.Sqrt(2 / (Math.PI * w * w));
            double G(double p)
            {
                double G2 = gamma * gamma * ws * wi * p, g2 = G2 - dk * dk / 4;
                if (g2 > 0) return 1 + G2 / g2 * Math.Pow(Math.Sinh(Math.Sqrt(g2) * L), 2);
                if (g2 < 0) return 1 + G2 / -g2 * Math.Pow(Math.Sin(Math.Sqrt(-g2) * L), 2);
                return 1 + G2 * L * L;
            }
            double expected = PulseAverage(G, PeakPower(ep, fwhm), fwhm);
            double collinear = PulseAverage(p => Math.Pow(Math.Cosh(gamma * Math.Sqrt(ws * wi * p) * L), 2), PeakPower(ep, fwhm), fwhm);
            Assert.Less(expected, 0.8 * collinear, "the mismatch lowers the gain");
            Assert.Close(expected, v["energy_signal_J"] / es, 0.02, 0, "signal gain");
        }

        /// <summary>A grating-phase-matched OPA in the dispersion-free crystal: a 1550 nm seed (main beam, <paramref name="beam"/>) and a
        /// 1030 nm pump of constant radius <paramref name="wPump"/>, crossing at <paramref name="alphaDeg"/> inside. Returns the element's values
        /// and the signal energy gain.</summary>
        private static (System.Collections.Generic.Dictionary<string, double> v, double gain) CrossedOpa(JsonObject beam, double wPump, double fwhm, double ep, double alphaDeg, double L)
        {
            const double es = 1e-15;
            var el = O("id", "opa", "type", "crystal", "crystal", Ideal(), "lengthM", L, "cut", O("thetaDeg", 90, "phiDeg", 0),
                "interaction", O("process", "opa", "type", "0", "noncollinearDeg", alphaDeg, "qpm", O("model", "averaged")), "overlap", "gaussian", "chi3", false,
                "beam", beam,
                "aux", A(O("role", "pump", "pulse", Gauss(1030e-9, fwhm, ep), "beam", O("kind", "gaussian", "radiusM", wPump), "delayS", 0.0)), "output", "signal");
            var v = Go(Sys(el), Spec(Gauss(1550e-9, fwhm, es), O("physics", O("selfSteepening", false)))).Records[0].Values;
            return (v, v["energy_signal_J"] / es);
        }

        /// <summary>Pulse-averaged signal gain cosh^2(G0 mean(f) L) of crossed Gaussian beams of radii <paramref name="wSig"/> and
        /// <paramref name="wPump"/> (the idler takes 1 / w_i^2 = 1 / w_s^2 + 1 / w_p^2), with f(z) = exp(-(z - L/2)^2 tan^2 a / (w_s^2 + w_p^2)).
        /// <paramref name="crossed"/> false gives the gain without the crossing loss (f = 1).</summary>
        private static double CrossedAnalytic(System.Collections.Generic.Dictionary<string, double> v, double wSig, double wPump, double fwhm, double ep, double L, bool crossed = true, double couplingScale = 1)
        {
            double ws = 2 * Math.PI * C / 1550e-9, wp = 2 * Math.PI * C / 1030e-9, wi = wp - ws;
            double slope = Math.Tan(v["angleToSignalDeg_pump"] * Math.PI / 180), wsum = Math.Sqrt(wSig * wSig + wPump * wPump);
            double wir = 1 / Math.Sqrt(1 / (wSig * wSig) + 1 / (wPump * wPump));
            double overlap = Math.Pow(2 / Math.PI, 1.5) / (wSig * wPump * wir) * Math.PI / (1 / (wSig * wSig) + 1 / (wPump * wPump) + 1 / (wir * wir));
            // effective coefficient as the engine reports it (the grating factor 2 / pi included), indices of the three directions
            double th = Math.PI / 2, ap = v["angleToSignalDeg_pump"] * Math.PI / 180, ai = v["angleToSignalDeg_idler"] * Math.PI / 180;
            double g0 = v["deffPmPerV"] * 1e-12 * Math.Sqrt(2 / (Eps0 * Math.Pow(C, 3) * Ne(th) * Ne(th + ai) * Ne(th + ap))) * overlap;
            // mean of exp(-(z - L/2)^2 slope^2 / wsum^2) over the crystal
            double mean = !crossed || slope == 0 ? 1.0 : Math.Sqrt(Math.PI) * wsum / (slope * L) * Erf(slope * L / (2 * wsum));
            return PulseAverage(p => Math.Pow(Math.Cosh(couplingScale * g0 * Math.Sqrt(ws * wi * p) * mean * L), 2), PeakPower(ep, fwhm), fwhm);
        }

        [Test(Category = "physics", Reference = "crossed Gaussian beams, phase matched by a grating: signal gain cosh^2(int G(z) dz) with G(z) = G0 exp(-(z - L/2)^2 tan^2(a) / (w_s^2 + w_p^2)), the Gaussian overlap of the two inputs", Tolerance = "0.5 % (10 ps); 1 ps: 1.5-4.5 % low (idler time walk)")]
        public void Nopa_CrossedBeams_GainLossFollowsTheGaussianOverlapAverage()
        {
            // a grating cancels the crossed-geometry mismatch of the dispersion-free crystal, so the gain depends on the overlap alone
            double w = 100e-6, L = 5e-3, alphaDeg = 3.0;
            var (v, gain) = CrossedOpa(O("kind", "gaussian", "zRayleighM", 100.0, "w0M", w), w, 10e-12, 20e-6, alphaDeg, L);
            double slope = Math.Tan(v["angleToSignalDeg_pump"] * Math.PI / 180);
            Assert.Greater(slope * L / (2 * Math.Sqrt(2) * w), 0.9, "the beams separate by about a radius at the faces");
            double expected = CrossedAnalytic(v, w, w, 10e-12, 20e-6, L), uncrossed = CrossedAnalytic(v, w, w, 10e-12, 20e-6, L, crossed: false);
            Assert.Greater(expected, 3.0, "a real gain");
            Assert.Less(expected, 0.7 * uncrossed, "the crossing costs gain");
            // 10 ps: 0.16 % (the collinear limit a = 0.05 deg is 0.3 % off on the same grid)
            Assert.Close(expected, gain, 0.005, 0, "signal gain with the crossing (10 ps)");
            // WP fix-8a: the 3 % that WP P3 left open is time walk, not the overlap. Along z the idler (9 deg inside) has the group delay
            // n_g / (c cos a_i): over 5 mm it trails the signal by L n_g (1 / cos a_i - 1) / c = 0.35 ps, a third of a 1 ps pulse. The
            // residual falls about as (walk / FWHM)^2 from 2.8 % at 1 ps to 0.8 % at 2 ps; at 10 ps it is 0.16 %, the level of the collinear
            // case (0.3 % at a = 0.05 deg on the same grid). The analytic formula has no walk.
            double ai = v["angleToSignalDeg_idler"] * Math.PI / 180, walk = L * NIdeal * (1 / Math.Cos(ai) - 1) / C;
            Assert.Close(0.35e-12, walk, 0.05, 0, "idler time walk over the crystal");
            var (v1, gain1) = CrossedOpa(O("kind", "gaussian", "zRayleighM", 100.0, "w0M", w), w, 1e-12, 2e-6, alphaDeg, L);
            double expected1 = CrossedAnalytic(v1, w, w, 1e-12, 2e-6, L);
            Assert.Close(expected1, expected, 1e-3, 0, "same peak power, same analytic gain");
            Assert.Greater(1 - gain1 / expected1, 0.015, "1 ps: the walk lowers the gain");
            Assert.Less(1 - gain1 / expected1, 0.045, "1 ps: by the walk's amount");
        }

        [Test(Category = "physics", Reference = "Gaussian beam radius w0 sqrt(1 + (z / zR)^2), zR = pi w0^2 n / lambda, in the Gaussian three-mode overlap", Tolerance = "0.1 %")]
        public void Nopa_FocusedSeed_TakesItsRadiusAtMidCrystal()
        {
            // WP fix-8a: WP P3 saw a 40 um seed give 15 % less gain than the constant-radius formula. The seed's waist sits at the entrance face
            // (zWaistM = 0) and zR = 5.5 mm in the crystal, so the 1-D model's radius (at L / 2) is 43.9 um: with that radius in the formula the
            // two agree; with the waist at mid-crystal or no diffraction the constant-radius formula holds.
            double w = 40e-6, L = 5e-3, fwhm = 10e-12, ep = 3.2e-6, alphaDeg = 0.05;
            var (v, gain) = CrossedOpa(O("kind", "gaussian", "w0M", w), w, fwhm, ep, alphaDeg, L);
            double zr = Math.PI * w * w * NIdeal / 1550e-9, wMid = w * Math.Sqrt(1 + Math.Pow(L / 2 / zr, 2));
            Assert.Close(43.9e-6, wMid, 2e-3, 0, "radius at mid-crystal");
            double constant = CrossedAnalytic(v, w, w, fwhm, ep, L), atMid = CrossedAnalytic(v, wMid, w, fwhm, ep, L);
            Assert.Less(gain, 0.92 * constant, "the diverging seed gains less than the constant-radius formula");
            Assert.Close(atMid, gain, 1e-3, 0, "waist at the entrance: the radius at L / 2");
            // the 1-D model takes one radius (at L / 2); the coupling of the diverging seed averaged over z, O(w(z)) / O(w(L / 2))
            double O3(double a) { double wi = 1 / Math.Sqrt(1 / (a * a) + 1 / (w * w)); return 1 / (a * w * wi) / (1 / (a * a) + 1 / (w * w) + 1 / (wi * wi)); }
            double avg = 0; int nz = 1000; for (int k = 0; k < nz; k++) { double z = (k + 0.5) * L / nz; avg += O3(w * Math.Sqrt(1 + Math.Pow(z / zr, 2))) / nz; }
            double alongZ = CrossedAnalytic(v, wMid, w, fwhm, ep, L, couplingScale: avg / O3(wMid));
            // that is 2.9 % below the engine here: the 1-D model's limit for a beam that diverges in the crystal (limitations.md; spatial model exact)
            Assert.Close(0.971, alongZ / gain, 0.005, 0, "z-averaged Gaussian coupling against the 1-D model's single radius");
            var (vm, gainMid) = CrossedOpa(O("kind", "gaussian", "w0M", w, "zWaistM", L / 2), w, fwhm, ep, alphaDeg, L);
            Assert.Close(CrossedAnalytic(vm, w, w, fwhm, ep, L), gainMid, 1e-3, 0, "waist at mid-crystal: the waist radius");
        }

        /// <summary>Error function (Abramowitz &amp; Stegun 7.1.26 is too coarse for 2 %: series to machine precision).</summary>
        private static double Erf(double x)
        {
            double sum = x, term = x;
            for (int n = 1; n < 100; n++) { term *= -x * x / n; sum += term / (2 * n + 1); }
            return 2 / Math.Sqrt(Math.PI) * sum;
        }

        // ------------------------------------------------------------------------------------------ geometry

        [Test(Reference = "the arms, externalAngleDeg and noncollinearDeg state the same geometry", Tolerance = "1e-6")]
        public void Nopa_CutFromTheArms_EqualsTheStatedAngle()
        {
            var run = PumpRun();
            var arms = Go(Nopa(4 * Math.PI / 180), run).Records.First(r => r.Id == "nopa").Values;
            var ext = Go(Nopa(0, O("process", "opa", "type", "I", "externalAngleDeg", 4.0)), run).Records.First(r => r.Id == "nopa").Values;
            var inside = Go(Nopa(0, O("process", "opa", "type", "I", "noncollinearDeg", arms["noncollinearDeg"])), run).Records.First(r => r.Id == "nopa").Values;
            Assert.Close(4.0 / 1.67, arms["noncollinearDeg"], 0.02, 0, "refracted into the crystal (n_p near 1.67)");
            foreach (var other in new[] { ext, inside })
            {
                Assert.Close(arms["thetaDeg"], other["thetaDeg"], 1e-6, 0, "cut");
                Assert.Close(arms["noncollinearDeg"], other["noncollinearDeg"], 1e-6, 0, "internal angle");
                // an external angle refracts at the pump's grid carrier, a stated internal one does not: 0.01 / m, 1e-5 rad over the crystal
                Assert.Close(arms["deltaK0PerM"], other["deltaK0PerM"], 0, 0.02, "mismatch");
                Assert.Close(arms["energy_signal_J"], other["energy_signal_J"], 1e-6, 0, "amplified signal");
            }
            Assert.Less(Math.Abs(arms["deltaK0PerM"]) * 1e-3, 0.3, "phase matched");
            Assert.Greater(arms["energy_signal_J"], 2e-9, "the seed is amplified");
        }

        [Test(Reference = "the idler must leave with a signal and a pump to set the direction", Tolerance = "exact")]
        public void AngleFromTheArms_WithoutASignalInput_IsRefused()
        {
            var s = Nopa(0.05);
            var x = s.Elements.First(e => e.Id == "nopa").Json;
            x.Set("aux", A(O("role", "idler", "fromPort", true, "beam", O("kind", "gaussian", "radiusM", 300e-6))));
            x.Set("inputs", O("idler", O("pulse", Gauss(1500e-9, 1e-12, 1e-9), "delayS", 0.0)));
            x.Set("next", O("out", "end", "idler", "virtual", "pump", "virtual"));
            Assert.Throws<Exception>(() => Go(s, PumpRun()), "signal");
        }

        [Test(Category = "physics", Reference = "Manley-Rowe: one signal and one idler photon per pump photon", Tolerance = "1e-4")]
        public void NoncollinearDfg_ConservesPhotons()
        {
            var r = Go(Nopa(4 * Math.PI / 180, process: "dfg", output: "idler", lengthM: 2e-3), Spec(Gauss(515e-9, 1e-12, 200e-6)));
            var v = r.Records.First(x => x.Id == "nopa").Values;
            Assert.Greater(v["energy_idler_J"], 1e-8, "the idler is made");
            Assert.Less(Math.Abs(v["manleyRoweResidual"]), 1e-4, "signal and idler gain photons at the same rate");
            // pump photons lost = idler photons made (narrowband pulses: one photon energy each)
            double hp = Hbar * 2 * Math.PI * C / v["wavelengthM_pump"], hi = Hbar * 2 * Math.PI * C / v["wavelengthM_idler"];
            Assert.Close((200e-6 - v["energy_pump_J"]) / hp, v["energy_idler_J"] / hi, 1e-3, 0, "pump photons");
        }

        [Test(Reference = "one crystal as a Sequential and as a Branched system", Tolerance = "1e-9")]
        public void SequentialAndBranched_GiveTheSameNopa()
        {
            JsonObject Crystal() => O("id", "nopa", "type", "crystal", "crystal", "BBO", "lengthM", 1e-3, "cut", "auto", "chi3", false,
                "interaction", O("process", "opa", "type", "I", "externalAngleDeg", 4.0), "mainRole", "pump", "output", "signal",
                "beam", O("kind", "gaussian", "w0M", 300e-6), "aux", A(O("role", "signal", "pulse", Gauss(800e-9, 1e-12, 1e-9), "delayS", 0.0, "beam", O("kind", "gaussian", "radiusM", 300e-6))));
            var seq = Go(Sys(Crystal()), PumpRun());
            var b = Sys(Crystal().Set("next", O("out", "end", "idler", "virtual", "pump", "virtual"))); b.Topology = SystemGraph.Branched;
            var br = Go(b, PumpRun());
            Assert.Close(seq.Output.TotalEnergyJ(), br.Output.TotalEnergyJ(), 1e-9, 0, "signal");
            Assert.Close(seq.Records[0].Values["outputTiltDeg_idler"], br.Records[0].Values["outputTiltDeg_idler"], 1e-9, 0, "idler direction");
        }
    }
}
