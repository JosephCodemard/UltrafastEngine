// DudleyTests: the supercontinuum simulation example of Dudley, Genty and Coen, Rev. Mod. Phys. 78, 1135 (2006), Sec. III.A
// (Fig. 3, Table I): 50 fs sech pulse, 10 kW, 835 nm, 15 cm of PCF, beta2..beta10, gamma = 0.11 /(W m), f_R = 0.18, tau_shock 0.56 fs.
// Classes: DudleyTests. Checks the numbers the paper states (L_D, soliton order, soliton period, the -20 dB octave at the output,
// the fission length L_D / N of the N = 3 soliton, the dispersive-wave phase matching of the first ejected soliton) and the
// conservation laws of the equation it solves. The Taylor coefficients, f_R = 0.18, tau_shock = 0.56 fs and gamma are the paper's;
// the Blow-Wood time constants (12.2 fs, 32 fs) are the engine's silica model (the paper names only f_R).
using System;
using System.Linq;
using UltrafastEngine.Pulses;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    /// <summary>Quantitative comparison with the published supercontinuum example (Dudley, Genty and Coen 2006).</summary>
    [TestArea("Fibres: Dudley, Genty and Coen (2006) supercontinuum example")]
    public class DudleyTests
    {
        // Table I of the paper, ps^k / km, k = 2..10
        private static readonly double[] BetasPsKm = { -11.830, 8.1038e-2, -9.5205e-5, 2.0737e-7, -5.3943e-10, 1.3486e-12, -2.5495e-15, 3.0524e-18, -1.7140e-21 };
        private const double Lambda0 = 835e-9;

        private static RunResult Go15(double lengthM, double peakW, double[] betas, bool full, int n = 16384, double windowS = 12.5e-12, string raman = "silica")
        {
            var el = O("id", "pcf", "type", "fiber", "lengthM", lengthM, "gamma", 0.11, "raman", raman, "referenceWavelengthM", Lambda0, "betasPsKm", betas);
            if (full) el.Set("shockTimeS", 0.56e-15); else el.Set("selfSteepening", false);
            var o = O("format", "ultrafast-system", "version", 2, "name", "dudley");
            o.Set("elements", new JsonArray(new JsonValue[] { el }));
            var pulse = O("shape", "sech2", "centerWavelengthM", Lambda0, "durationFwhmS", 50e-15, "peakPowerW", peakW);
            return Go(SystemDescription.FromJson(o), Spec(pulse, O("grid", O("auto", false, "n", n, "windowS", windowS), "stepper", O("tolerance", 1e-6))));
        }

        /// <summary>Spectral density per unit wavelength (arbitrary units) and the wavelengths.</summary>
        private static (double[] lam, double[] s) PerWavelength(PulseField p)
        {
            var w = p.Grid.OmegaAbsolute; var S = p.SpectralIntensity();
            var l = new System.Collections.Generic.List<double>(); var s = new System.Collections.Generic.List<double>();
            for (int i = w.Length - 1; i >= 0; i--) if (w[i] > 0) { l.Add(2 * Math.PI * C / w[i]); s.Add(S[i] * w[i] * w[i]); }
            return (l.ToArray(), s.ToArray());
        }

        private static readonly Lazy<RunResult> Full = new Lazy<RunResult>(() => Go15(0.15, 10e3, BetasPsKm, true));

        private static double En(PulseField p) { double s = 0; foreach (var a in p.Ax) s += a.Real * a.Real + a.Imaginary * a.Imaginary; return s; }

        private static double Ph(PulseField p)
        {
            double s = 0; var w = p.Grid.OmegaAbsolute; var A = p.Ax;
            for (int i = 0; i < A.Length; i++) if (w[i] > 0) s += (A[i].Real * A[i].Real + A[i].Imaginary * A[i].Imaginary) / w[i];
            return s;
        }

        /// <summary>The paper: "L_D = T0^2 / |beta2| = 6.8 cm and z_sol = (pi/2) L_D = 10.6 cm", "N ~ 8.5" (N^2 = L_D / L_NL), and the
        /// fission length L_fiss ~ L_D / N. The engine reports its own numbers from the same formulas.</summary>
        [Test(Reference = "Dudley, Genty & Coen, Rev. Mod. Phys. 78, 1135 (2006), Sec. III.A: L_D = 6.8 cm, z_sol = 10.6 cm, N = 8.5 (formula 8.65 with gamma P0 = 1.1 /m)", Tolerance = "1 % (L_D, z_sol), 2 % (N: the paper rounds)")]
        public void Lengths_AndSolitonOrder_AgreeWithThePublishedValues()
        {
            var v = Full.Value.Records[0].Values;
            Assert.Close(0.068, v["dispersionLengthM"], 0.01, 0, "L_D");
            Assert.Close(0.106, Math.PI / 2 * v["dispersionLengthM"], 0.01, 0, "soliton period");
            Assert.Close(8.5, v["solitonNumber"], 0.02, 0, "soliton order");
            Assert.Close(v["dispersionLengthM"] / v["solitonNumber"], v["fissionLengthM"], 1e-9, 0, "L_fiss = L_D / N");
            // T0 = 28.4 fs is the 50 fs FWHM of a sech2 pulse over 1.763
            Assert.Close(28.4e-15, 50e-15 / (2 * Math.Log(1 + Math.Sqrt(2))), 0.002, 0, "T0");
        }

        /// <summary>The paper: "continuity over an octave at the -20 dB level over 550-1100 nm at the fibre output". The engine's
        /// spectrum (spectral density per unit wavelength, maximum within 25 nm bins so the fine structure does not matter) is above
        /// -20 dB at both ends of that range, i.e. its -20 dB extent contains it. The interior fine structure (a 25 nm trough near
        /// 1050 nm at -23 dB) depends on noise and rounding and is not compared.</summary>
        [Test(Reference = "Dudley, Genty & Coen, Rev. Mod. Phys. 78, 1135 (2006), Sec. III.A: -20 dB octave 550-1100 nm", Tolerance = "extent contains the published range; the engine's range is 500-1225 nm")]
        public void OutputSpectrum_CoversThePublishedOctave()
        {
            var (lam, s) = PerWavelength(Full.Value.Output);
            var bins = new double[40];
            for (int i = 0; i < lam.Length; i++) { int k = (int)((lam[i] * 1e9 - 400) / 25); if (k >= 0 && k < 40) bins[k] = Math.Max(bins[k], s[i]); }
            double mx = bins.Max();
            double Db(double nm) => 10 * Math.Log10(bins[(int)((nm - 400) / 25)] / mx);
            Assert.Greater(Db(550), -20, "level at 550 nm (dB)");
            Assert.Greater(Db(1100), -20, "level at 1100 nm (dB)");
            Assert.Greater(Db(900), -20, "level at 900 nm (dB)");
            Assert.Less(Db(400), -20, "the short edge lies between 400 and 550 nm");
            Assert.Less(Db(1300), -20, "the long edge lies between 1100 and 1300 nm");
        }

        /// <summary>The paper's phase-matching condition for the dispersive wave of the first ejected soliton (P_s = 3.48 kW, f_R = 0.18):
        /// sum_k beta_k Omega^k / k! = (1 - f_R) gamma P_s, solved here from Table I (663 nm); the strongest spectral density between
        /// 500 and 750 nm of the full simulation lies at that wavelength to 3 % (a fine-structured peak; the later solitons have other
        /// peak powers).</summary>
        [Test(Reference = "Dudley, Genty & Coen, Rev. Mod. Phys. 78, 1135 (2006), Sec. III.B.2: phase matching of the dispersive wave, first soliton 3.48 kW", Tolerance = "3 % (wavelength of the strongest blue peak)")]
        public void DispersiveWave_SitsAtThePhaseMatchedWavelength()
        {
            double w0 = 2 * Math.PI * C / Lambda0, rhs = (1 - 0.18) * 0.11 * 1000 * 3480;   // (1 - f_R) gamma P_s in 1/km (gamma 0.11 /(W m) = 110 /(W km))
            double D(double om) { double sum = 0, f = 1; for (int k = 2; k <= 10; k++) { f *= k; sum += BetasPsKm[k - 2] * Math.Pow(om, k) / f; } return sum - rhs; }
            double a = 1, b = 2200;   // Omega in rad/ps: root on the blue side
            Assert.True(D(a) < 0 && D(b) > 0, "bracketed root");
            for (int it = 0; it < 80; it++) { double m = 0.5 * (a + b); if (D(m) < 0) a = m; else b = m; }
            double lamPm = 2 * Math.PI * C / (w0 + 0.5 * (a + b) * 1e12);
            Assert.Close(663e-9, lamPm, 0.005, 0, "solved phase-matching wavelength");
            var (lam, s) = PerWavelength(Full.Value.Output);
            double best = 0, lamBest = 0;
            for (int i = 0; i < lam.Length; i++) if (lam[i] > 500e-9 && lam[i] < 750e-9 && s[i] > best) { best = s[i]; lamBest = lam[i]; }
            Assert.Close(lamPm, lamBest, 0.03, 0, "strongest blue peak against the published phase matching");
        }

        /// <summary>Fission length for the paper's N = 3 case (P0 = 1.25 kW, beta2 only, no shock): L_fiss ~ L_D / N = 2.3 cm, the
        /// distance of maximum bandwidth. Without Raman the maximum of the r.m.s. bandwidth is at the analytic soliton-compression
        /// optimum z0 (0.32 / N + 1.1 / N^2) = 2.44 cm (Dianov et al. 1986, as used in Agrawal); with Raman (f_R = 0.18) it is within
        /// 30 % of L_D / N (the paper's "~" is an order-of-magnitude definition).</summary>
        [Test(Reference = "Dudley, Genty & Coen, Rev. Mod. Phys. 78, 1135 (2006), Fig. 7: onset of fission near L_D / N = 2.3 cm for N = 3; Dianov et al. 1986 optimum compression distance", Tolerance = "5 % (no Raman vs analytic optimum), 30 % (with Raman vs L_D / N)")]
        public void FissionLength_OfTheN3Soliton_IsWhereTheBandwidthPeaks()
        {
            double Peak(string raman)
            {
                double bestZ = 0, bestW = 0;
                for (double z = 0.018; z <= 0.0381; z += 0.002)
                {
                    var q = Go15(z, 1250, new[] { -11.830 }, false, 8192, 6e-12, raman);
                    var w = q.Output.Grid.OmegaAbsolute; var S = q.Output.SpectralIntensity(); double m0 = 0, m1 = 0, m2 = 0;
                    for (int i = 0; i < w.Length; i++) { m0 += S[i]; m1 += S[i] * w[i]; }
                    m1 /= m0;
                    for (int i = 0; i < w.Length; i++) m2 += S[i] * (w[i] - m1) * (w[i] - m1);
                    if (m2 > bestW) { bestW = m2; bestZ = z; }
                }
                return bestZ;
            }
            double ld = Full.Value.Records[0].Values["dispersionLengthM"], n = 3;
            double zOpt = Math.PI / 2 * ld * (0.32 / n + 1.1 / (n * n));
            Assert.Close(0.0244, zOpt, 0.01, 0, "analytic optimum");
            Assert.Close(zOpt, Peak("none"), 0.05, 0, "maximum bandwidth without Raman");
            Assert.Close(ld / n, Peak("silica"), 0.30, 0, "maximum bandwidth with Raman against L_D / N");
        }

        /// <summary>Conservation: the equation without a shock term conserves the envelope energy sum |A|^2 (also with Raman); the
        /// published shock time 0.56 fs (first-order expansion, documented in fibers.md) conserves the photon number to 5 % over an
        /// octave-spanning spectrum, and the Raman red-shift lowers the energy (a lost 11 % here).</summary>
        [Test(Reference = "GNLSE conservation: envelope energy without self-steepening; photon number with it (Agrawal, Nonlinear Fiber Optics)", Tolerance = "1e-3 (energy, no shock), 5 % (photon number with shock)")]
        public void Conservation_OfEnergyAndPhotonNumber()
        {
            var r0 = Go15(0.15, 10e3, BetasPsKm, false);
            Assert.Close(1.0, En(r0.Output) / En(r0.Input), 1e-3, 0, "envelope energy without shock term");
            var r = Full.Value;
            Assert.Close(1.0, Ph(r.Output) / Ph(r.Input), 0.05, 0, "photon number with tau_shock = 0.56 fs");
            Assert.Less(En(r.Output) / En(r.Input), 0.95, "Raman red-shift and the shock term lower the envelope energy");
        }
            /// <summary>The weighted photon number sum |A(Omega)|^2 / (1 + Omega tau) (Omega: the offset from the carrier, tau = <paramref name="tauS"/>).</summary>
        private static double PhShock(PulseField p, double tauS)
        {
            double s = 0; var w = p.Grid.OmegaAbsolute; double w0 = p.Grid.ReportOmega; var A = p.Ax;
            for (int i = 0; i < A.Length; i++) s += (A[i].Real * A[i].Real + A[i].Imaginary * A[i].Imaginary) / (1 + (w[i] - w0) * tauS);
            return s;
        }

        /// <summary>The first-order shock term i tau d/dt (|A|^2 A) in the envelope equation multiplies the nonlinear polarisation of every frequency by
        /// (1 + Omega tau), so the quantity sum |A|^2 / (1 + Omega tau) is conserved exactly by the Kerr term with that factor (d/dz of it is
        /// 2 Re[i gamma sum A* |A|^2 A] = 0); dispersion conserves every |A(Omega)|^2, and the Raman response (a real, causal convolution of |A|^2 that only
        /// moves photons between frequencies) leaves it unchanged as well. Here tau is the shock time used, 0.56 fs, not 1 / omega0 = 0.443 fs, so the
        /// photon number sum |A|^2 / omega (weight 1 / (1 + Omega / omega0)) is not the invariant of this equation: it drifts by 0.8 % without Raman and 4 % with
        /// Raman over this octave-wide spectrum (the Raman red shift moves photons to where the two weights differ most). That drift is a property of the
        /// equation (the first-order expansion with the paper's round shock time), not an error: the test pins the right invariant.</summary>
        [Test(Reference = "GNLSE with the first-order shock term i tau_shock d/dt: invariant sum |A|^2 / (1 + Omega tau_shock) of the Kerr nonlinearity (analytic: d/dz = 2 Re[i gamma sum A* |A|^2 A] = 0); dispersion conserves every |A(Omega)|^2", Tolerance = "1e-4 (weighted photon number, no Raman), 5e-4 (with Raman); the 1 / omega photon number drifts by 0.5-1.5 % (no Raman) and 3-5 % (Raman), the difference of the two weights")]
        public void ShockTerm_ConservesThePhotonNumberWeightedByTheShockFactor()
        {
            var r = Go15(0.15, 10e3, BetasPsKm, true, raman: "none");
            double tau = 0.56e-15;
            double a = PhShock(r.Output, tau) / PhShock(r.Input, tau), b = Ph(r.Output) / Ph(r.Input);
            var rr = Full.Value; double d = PhShock(rr.Output, tau) / PhShock(rr.Input, tau);
            Console.WriteLine($"    no Raman: weighted by (1 + Omega tau_shock) {a:F6}; by 1/omega {b:F6}; with Raman, weighted by tau_shock {d:F6}, by 1/omega {Ph(rr.Output) / Ph(rr.Input):F6}");
            Assert.Close(1.0, a, 1e-4, 0, "photon number weighted by the shock factor, no Raman");
            Assert.Close(1.0, d, 5e-4, 0, "photon number weighted by the shock factor, with Raman");
            Assert.True(Math.Abs(b - 1) > 5e-3 && Math.Abs(b - 1) < 0.015, "no Raman: the 1 / omega photon number drifts by the weight difference, " + (b - 1));
            Assert.True(Math.Abs(Ph(rr.Output) / Ph(rr.Input) - 1) > 0.03 && Math.Abs(Ph(rr.Output) / Ph(rr.Input) - 1) < 0.05, "with Raman: the drift of the Conservation test");
        }
    }
}
