// DispersionOnlyAnalogueTests: benchmarks of the Luna.jl example list reproduced as dispersion-only analogues in a glass fibre with Taylor dispersion (the hollow-core
// capillary mode of the Luna examples is not modelled; the physics under test is the same): the soliton self-frequency shift against Gordon's formula (L3) and the
// resonant dispersive wave against the phase-matching condition (L4).
// Classes: DispersionOnlyAnalogueTests.
using System;
using System.Linq;
using UltrafastEngine.Pulses;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Fibres: dispersion-only analogues of the Luna examples")]
    public class DispersionOnlyAnalogueTests
    {
        private const double Lam = 1550e-9, Beta2 = -2e-26, Gamma = 1e-3;

        private static RunResult Fibre(double len, double[] betas, double t0, string raman, double nSoliton = 1, int n = 8192, double window = 8e-12, bool steep = false, double? shock = null)
        {
            var el = O("id", "f", "type", "fiber", "lengthM", len, "betasSkPerM", betas, "gamma", Gamma, "raman", raman, "referenceWavelengthM", Lam);
            if (steep) el.Set("shockTimeS", shock ?? 1 / W(Lam)); else el.Set("selfSteepening", false);
            var o = O("format", "ultrafast-system", "version", 2, "name", "analogue");
            o.Set("elements", new JsonArray(new JsonValue[] { el }));
            double p0 = nSoliton * nSoliton * Math.Abs(betas[0]) / (Gamma * t0 * t0);
            var pulse = O("shape", "sech2", "centerWavelengthM", Lam, "durationFwhmS", 1.7627 * t0, "peakPowerW", p0);
            return Go(SystemDescription.FromJson(o), Spec(pulse, O("grid", O("auto", false, "n", n, "windowS", window), "stepper", O("tolerance", 1e-8))));
        }

        [Test(Reference = "Gordon, Opt. Lett. 11, 662 (1986): d(Omega)/dz = -8 T_R |beta2| / (15 T0^4) for a fundamental sech soliton; the same coefficient with 1/T0^4 and 8/15 is printed as Eq. (26) of Karpov et al. (arXiv:1610.08145, fetched 2026-12-21, 'identical to the form previously derived'), T_R = f_R * first moment of h_R (Blow-Wood: 2 tau1^2 tau2 / (tau1^2 + tau2^2) = 8.12 fs, f_R 0.18)",
            Tolerance = "5 % against first-order perturbation theory with the full response, 35 % against the linear-slope formula (response time not small against T0)")]
        public void Ssfs_FollowsFirstOrderTheory_AndGordonsFormulaInItsLimit()
        {
            const double t1 = 12.2e-15, t2 = 32e-15, fR = 0.18;
            double tR = fR * 2 * t1 * t1 * t2 / (t1 * t1 + t2 * t2);
            double Slope(double t0)
            {
                double ld = t0 * t0 / Math.Abs(Beta2);
                var a = Fibre(4 * ld, new[] { Beta2 }, t0, "silica"); var b = Fibre(12 * ld, new[] { Beta2 }, t0, "silica");
                return (SpectralCentroid(b.Output) - SpectralCentroid(a.Output)) / (8 * ld);
            }
            double[] t0s = { 50e-15, 70e-15 }; var rate = new double[2];
            // first-order perturbation theory with the full response: d(Omega)/dz = -(gamma / E) f_R | integral h(tau) G(tau) dtau |, G(tau) = integral I(t) dI(t - tau)/dt dt, I = P0 sech^2(t / T0);
            // dividing G by tau and letting tau -> 0 gives Gordon's T_R form, so this is Gordon's formula without the linear-slope approximation
            double Perturbative(double t0)
            {
                double p0 = Math.Abs(Beta2) / (Gamma * t0 * t0), e = 2 * p0 * t0, dt = t0 / 200, sum = 0;
                for (double tau = dt; tau < 400e-15; tau += dt)
                {
                    double h = (t1 * t1 + t2 * t2) / (t1 * t2 * t2) * Math.Exp(-tau / t2) * Math.Sin(tau / t1), g = 0;
                    for (double t = -25 * t0; t < 25 * t0; t += dt)
                    {
                        double x = (t - tau) / t0, d = -2 * p0 / t0 * Math.Tanh(x) / (Math.Cosh(x) * Math.Cosh(x));   // dI/dt at t - tau
                        g += p0 / (Math.Cosh(t / t0) * Math.Cosh(t / t0)) * d * dt;
                    }
                    sum += h * g * dt;
                }
                return -Gamma / e * fR * Math.Abs(sum);
            }
            for (int i = 0; i < 2; i++)
            {
                rate[i] = Slope(t0s[i]);
                double gordon = -8 * tR * Math.Abs(Beta2) / (15 * Math.Pow(t0s[i], 4));
                Console.WriteLine($"    T0 = {t0s[i] * 1e15} fs: measured {rate[i]:E4} rad/s per m, Gordon {gordon:E4} (ratio {rate[i] / gordon:F4}); T_R = {tR * 1e15:F3} fs");
                double full = Perturbative(t0s[i]);
                Console.WriteLine($"      first-order theory with the full response: {full:E4} (measured / theory {rate[i] / full:F4})");
                Assert.Close(full, rate[i], 0.05, 0, "centroid rate against first-order theory with the full Blow-Wood response at T0 = " + t0s[i]);
                Assert.Close(gordon, rate[i], 0.35, 0, "centroid rate against Gordon's linear-slope formula at T0 = " + t0s[i] + " (the response time is 0.25-0.65 T0 here, so the linear slope overestimates the response)");
            }
            // the linear-slope formula is the limit of a short response: the measured / Gordon ratio moves towards 1 as T0 grows (1.26 at 50 fs, 1.14 at 70 fs)
            double gr0 = rate[0] / (-8 * tR * Math.Abs(Beta2) / (15 * Math.Pow(t0s[0], 4))), gr1 = rate[1] / (-8 * tR * Math.Abs(Beta2) / (15 * Math.Pow(t0s[1], 4)));
            Assert.True(gr0 > gr1 && gr1 > 1, "ratio to Gordon's formula approaches 1 from above: " + gr0 + ", " + gr1);
        }

        /// <summary>Spectral peak position (rad/s from the carrier) of the output in the offset band [lo, hi].</summary>
        private static double BandPeak(PulseField p, double lo, double hi)
        {
            var off = p.Grid.OmegaOffset; var sp = p.SpectralIntensity(); int best = -1;
            for (int i = 0; i < off.Length; i++) if (off[i] >= lo && off[i] <= hi && (best < 0 || sp[i] > sp[best])) best = i;
            return off[best];
        }

        [Test(Reference = "Resonant dispersive wave (Akhmediev & Karlsson, Phys. Rev. A 51, 2602 (1995); Travers et al., Nature Photonics 13, 547 (2019) for the hollow-fibre case): the wave is emitted where the linear dispersion in the soliton's frame equals the soliton's nonlinear phase, " +
            "beta2 Omega^2 / 2 + beta3 Omega^3 / 6 - delta Omega = gamma P0 / 2 (Raman and self-steepening off); delta = beta3 <Omega^2> / 2 = beta3 / (6 T0^2) is the group-delay shift the third-order dispersion gives the soliton (first order in beta3; <Omega^2> = 1 / (3 T0^2) of a sech^2 spectrum). " +
            "Without delta the root is 7 % low here, because beta3 / (|beta2| T0) = 1 is not small (the wave must lie in the soliton's spectral tail to be seen)",
            Tolerance = "2 % of the corrected root at 0.5 and 0.75 m (0.07 % and 1.1 % measured); the recoil of the soliton moves the peak by about 1 % per 0.25 m, so the peak is gated at short lengths")]
        public void DispersiveWave_SitsAtThePhaseMatchingRoot()
        {
            double t0 = 50e-15, b3 = 1e-39, p0 = Math.Abs(Beta2) / (Gamma * t0 * t0);
            double Root(double delta)
            {
                double lo = 3e13, hi = 3e14;
                for (int i = 0; i < 200; i++) { double m = 0.5 * (lo + hi), d = Beta2 * m * m / 2 + b3 * m * m * m / 6 - delta * m - Gamma * p0 / 2; if (d < 0) lo = m; else hi = m; }
                return 0.5 * (lo + hi);
            }
            double naive = Root(0), root = Root(b3 / (6 * t0 * t0));
            Console.WriteLine($"    root without the group-delay shift {naive:E4}, with {root:E4} rad/s ({root / 2 / Math.PI * 1e-12:F2} THz)");
            Assert.True(root / naive > 1.05, "the group-delay shift moves the root by more than 5 %: " + root / naive);
            foreach (double len in new[] { 0.5, 0.75 })
            {
                var r = Fibre(len, new[] { Beta2, b3 }, t0, "none", 1, 1 << 15, 80e-12);
                double got = BandPeak(r.Output, 0.6 * root, 1.5 * root);
                Console.WriteLine($"    L = {len} m: emitted peak {got:E4} (ratio to the corrected root {got / root:F4}, to the naive root {got / naive:F4})");
                Assert.Close(root, got, 0.02, 0, "dispersive wave offset at L = " + len);
            }
        }
    }
}
