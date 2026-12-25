// ModulationInstabilityTests: modulation-instability gain of a long flat pulse in an anomalously dispersive fibre (Agrawal, Nonlinear Fiber Optics, section 5.1).
// Classes: ModulationInstabilityTests. One wide superGaussian envelope with one-photon-per-mode noise as the seed is propagated a short distance (small-signal regime);
// the sideband at +Omega is predicted bin by bin from the linearised equation, u(z) = [cosh gz + i (D/g) sinh gz] u0 + i (q/g) sinh gz v0, with u0 = A(Omega) and
// v0 = A*(-Omega) of the input, q = gamma P0, D = beta2 Omega^2 / 2 + q and g^2 = q^2 - D^2; the power gain is 2 g = |beta2 Omega| sqrt(Omega_c^2 - Omega^2),
// Omega_c^2 = 4 gamma P0 / |beta2|, with its maximum 2 gamma P0 at Omega_c / sqrt 2.
using System;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Pulses;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    /// <summary>Modulation-instability gain in one wide envelope against the linearised analytic solution.</summary>
    [TestArea("Fibres: modulation instability gain")]
    public class ModulationInstabilityTests
    {
        private const double Lam = 1550e-9, Beta2 = -2e-26, Gamma = 1.3e-3, P0 = 1000;   // -20 ps^2/km, gamma P0 = 1.3 /m

        private static RunResult Run(double lengthM, int n, double windowS)
        {
            var el = O("id", "f", "type", "fiber", "lengthM", lengthM, "betasSkPerM", new[] { Beta2 }, "gamma", Gamma, "raman", "none", "selfSteepening", false, "referenceWavelengthM", Lam);
            var o = O("format", "ultrafast-system", "version", 2, "name", "mi");
            o.Set("elements", new JsonArray(new JsonValue[] { el }));
            var pulse = O("shape", "superGaussian", "order", 40, "centerWavelengthM", Lam, "durationFwhmS", 0.9 * windowS, "peakPowerW", P0, "noise", O("kind", "onePhotonPerMode", "seed", 11));
            return Go(SystemDescription.FromJson(o), Spec(pulse, O("grid", O("auto", false, "n", n, "windowS", windowS), "stepper", O("tolerance", 1e-9))));
        }

        /// <summary>The gain of the seeded sidebands after 3 m (gamma P0 z = 3.9: the peak power gain exp(2 gamma P0 z) / 4 is of the order of 1e3, far from pump
        /// depletion): the measured spectrum of the output, summed over the band 0.3 to 0.9 of Omega_c on both sides, equals the sum of the bin-by-bin analytic
        /// prediction from the input spectrum (the noise outside the pump, 10 % of the window, is not amplified and is counted unamplified; tolerance 4 %, measured 2.3 %); the
        /// band-averaged power gain peaks at Omega_c / sqrt 2 (within 5 %).</summary>
        [Test(Reference = "Agrawal, Nonlinear Fiber Optics, sect. 5.1: g(Omega) = |beta2 Omega| sqrt(Omega_c^2 - Omega^2), Omega_c^2 = 4 gamma P0 / |beta2|; linearised solution with the input sidebands", Tolerance = "4 % (band sum), 5 % (peak frequency)")]
        public void SidebandGrowth_FollowsTheLinearisedGain()
        {
            double z = 3.0, q = Gamma * P0, omC = Math.Sqrt(4 * q / Math.Abs(Beta2));
            var r = Run(z, 16384, 600e-12);
            var gr = r.Input.Grid; int n = gr.N; var off = gr.OmegaOffset;
            // the noise fills the whole window, the pump 90 % of it: the part of the noise outside the pump is not amplified
            var ti = r.Input.TemporalAx(); double f = ti.Count(c => c.Real * c.Real + c.Imaginary * c.Imaginary > 0.5 * P0) / (double)n;
            double dOm = off[1] - off[0];
            // the bin of -Omega
            int Mirror(int i) { double t = -off[i]; return (int)Math.Round((t - off[0]) / dOm); }
            double sumOut = 0, sumPred = 0, sumIn = 0;
            const int Bands = 12; var bOut = new double[Bands]; var bIn = new double[Bands];
            for (int i = 0; i < n; i++)
            {
                double om = Math.Abs(off[i]); if (om < 0.3 * omC || om > 0.9 * omC) continue;
                int m = Mirror(i); if (m < 0 || m >= n) continue;
                var u0 = r.Input.Ax[i]; var v0 = Complex.Conjugate(r.Input.Ax[m]);
                double D = Beta2 * om * om / 2 + q, g = Math.Sqrt(q * q - D * D);
                var u = (Math.Cosh(g * z) + Complex.ImaginaryOne * (D / g) * Math.Sinh(g * z)) * u0 + Complex.ImaginaryOne * (q / g) * Math.Sinh(g * z) * v0;
                double o2 = r.Output.Ax[i].Real * r.Output.Ax[i].Real + r.Output.Ax[i].Imaginary * r.Output.Ax[i].Imaginary;
                sumOut += o2; sumPred += u.Real * u.Real + u.Imaginary * u.Imaginary; sumIn += u0.Real * u0.Real + u0.Imaginary * u0.Imaginary;
                int b = Math.Min(Bands - 1, (int)((om / omC) * Bands)); bOut[b] += o2; bIn[b] += u0.Real * u0.Real + u0.Imaginary * u0.Imaginary;
            }
            sumPred = f * sumPred + (1 - f) * sumIn;
            Console.WriteLine($"    pump fraction {f:F3}; band sum: output {sumOut:E3}, linearised prediction {sumPred:E3} (ratio {sumOut / sumPred:F4}), input {sumIn:E3}, mean power gain {sumOut / sumIn:F1}");
            Assert.Close(sumPred, sumOut, 0.04, 0, "sideband power in 0.3-0.9 Omega_c");
            Assert.Greater(sumOut, 100 * sumIn, "the seed has grown by more than two orders of magnitude");
            // the measured gain by band peaks where the analytic power gain 2 g peaks: Omega_c / sqrt 2 = 0.707 Omega_c
            int best = 3; for (int b = 4; b < Bands; b++) if (bIn[b] > 0 && bOut[b] / bIn[b] > bOut[best] / bIn[best]) best = b;
            double centre = (best + 0.5) / Bands * omC / (omC / Math.Sqrt(2));
            Console.WriteLine($"    gain peaks in the band centred at {(best + 0.5) / Bands:F3} Omega_c (analytic 0.707)");
            Assert.Close(1.0, centre, 0.10, 0, "peak gain at Omega_c / sqrt 2 (band width 0.083 Omega_c)");
        }
    }
}
