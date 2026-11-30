// HollowCapillaryTests: the fiber element's "capillary" block, the EH_1m mode of a gas-filled hollow capillary (WP W1).
// Classes: HollowCapillaryTests. Checks: loss and beta2 of the EH11 mode against the closed forms of Marcatili and Schmeltzer (1964)
// to 1e-6; an end-to-end linear run whose per-frequency transmission and spectral phase are the Marcatili-Schmeltzer gamma(omega) L;
// the EH11 effective area 1.4972 a^2 from the J0 profile; a gas fill keeps its n2, rotational Raman, no silica Raman, and ionisation
// through the gas branch; input errors.
using System;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Materials;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    /// <summary>Hollow-capillary gas waveguide (fiber "capillary", docs/reference/fibers.md#hollow-capillary).</summary>
    [TestArea("Fibres: hollow-capillary gas waveguide (Marcatili-Schmeltzer)")]
    public class HollowCapillaryTests
    {
        private const double Lam = 800e-9, Cl = 299792458.0;
        private const double U11 = 2.404825557695773;   // first zero of J0 (Abramowitz and Stegun, table 9.5)

        private static SystemDescription Cap(JsonObject fiber, JsonObject materials = null)
        {
            var o = O("format", "ultrafast-system", "version", 2, "name", "capillary");
            if (materials != null) o.Set("materials", materials);
            o.Set("elements", new JsonArray(new JsonValue[] { fiber }));
            return SystemDescription.FromJson(o);
        }

        private static JsonObject Fiber(double L, double a, string material, params object[] extra)
        {
            var el = O("id", "f", "type", "fiber", "lengthM", L, "material", material, "capillary", O("coreRadiusM", a, "claddingIndex", 1.45));
            foreach (var p in O(extra)) el.Set(p.Key, p.Value);
            return el;
        }

        private static JsonObject Vacuum() => O("vac", O("index", O("kind", "constant", "value", 1.0)));

        /// <summary>Marcatili and Schmeltzer (1964), core of index 1: gamma = k [1 - (1/2)(u lambda / 2 pi a)^2 (1 - i nu_n lambda / (pi a))],
        /// nu_n = (nu^2 + 1) / (2 sqrt(nu^2 - 1)); written out here in the paper's own variables (lambda, a), not in the engine's.</summary>
        private static Complex MsGamma(double lambda, double a, double nu, double u)
        {
            double k = 2 * Math.PI / lambda, nun = (nu * nu + 1) / (2 * Math.Sqrt(nu * nu - 1)), q = u * lambda / (2 * Math.PI * a);
            return k * (1 - 0.5 * q * q * (1 - Complex.ImaginaryOne * nun * lambda / (Math.PI * a)));
        }

        /// <summary>The compiled mode index and power loss of a vacuum-filled capillary equal the 1964 closed forms (beta = Re gamma,
        /// power loss = 2 Im gamma) to 1e-12 / 1e-9, and beta2 of the mode equals d^2 Re(gamma)/d omega^2 = -u^2 c / (a^2 omega^3) to 1e-6
        /// (Richardson-extrapolated second difference of the 1964 formula). Known number: EH11 at 800 nm, a = 125 um, fused silica
        /// (nu = 1.45) loses 0.61598 dB/m (computed here, not a published number).</summary>
        [Test(Reference = "Marcatili & Schmeltzer, Bell Syst. Tech. J. 43, 1783 (1964): gamma_nm of the EH modes of a hollow dielectric guide", Tolerance = "1e-6")]
        public void Eh11_LossAndBeta2_MatchMarcatiliSchmeltzer()
        {
            foreach (var (a, lam, nu) in new[] { (125e-6, 800e-9, 1.45), (50e-6, 1030e-9, 1.45), (250e-6, 1800e-9, 1.6) })
            {
                var r = Go(Cap(Fiber(1.0, a, "vac", "nonlinear", false, "capillary", O("coreRadiusM", a, "claddingIndex", nu)), Vacuum()), Spec(Gauss(lam, 50e-15, 1e-9)));
                var m = r.Compiled.Materials["fiber:f"];
                double w = 2 * Math.PI * Cl / lam;
                var ms = MsGamma(lam, a, nu, U11);
                double beta = m.IndexAt(w) * w / Cl;
                Assert.True(Math.Abs(beta - ms.Real) / Math.Abs(ms.Real - w / Cl) < 1e-9, $"beta: engine {beta} vs MS {ms.Real} (a {a})");
                var al = new double[1]; m.Attenuation.Evaluate(new[] { w }, al);
                Assert.True(Math.Abs(al[0] - 2 * ms.Imaginary) / (2 * ms.Imaginary) < 1e-9, $"loss: engine {al[0]} /m vs MS {2 * ms.Imaginary} /m");
                // beta2 from the 1964 formula: Richardson extrapolation of central differences of the waveguide term Re(gamma) - k
                Func<double, double> wg = x => MsGamma(2 * Math.PI * Cl / x, a, nu, U11).Real - x / Cl;
                Func<double, double> d2 = h => (wg(w + h) - 2 * wg(w) + wg(w - h)) / (h * h);
                double h0 = 0.02 * w, b2ms = (4 * d2(h0 / 2) - d2(h0)) / 3;   // the O(h^2) error cancels
                double b2 = HollowCapillaryMode.WaveguideBeta2(w, 1.0, a, U11);
                Assert.True(Math.Abs(b2 - b2ms) / Math.Abs(b2ms) < 1e-6, $"beta2: engine {b2} vs MS {b2ms} s^2/m");
            }
            // the textbook number: 125 um bore, 800 nm, nu = 1.45
            double dbPerM = 2 * MsGamma(800e-9, 125e-6, 1.45, U11).Imaginary * 10 / Math.Log(10);
            Assert.True(Math.Abs(dbPerM - 0.61598) < 2e-5, "EH11 loss " + dbPerM + " dB/m");
        }

        /// <summary>End to end: a linear run through 0.5 m of a vacuum-filled 50 um capillary. Per frequency, the power transmission is
        /// exp(-2 Im(gamma) L) and the spectral phase, after the frame's group delay at the carrier, is [beta - beta0 - beta1 Omega] L.</summary>
        [Test(Reference = "Marcatili & Schmeltzer (1964): exp(i gamma L) per frequency", Tolerance = "1e-9 (transmission), 1e-6 (phase)")]
        public void LinearRun_TransmissionAndPhase_AreExpIGammaL()
        {
            double a = 50e-6, L = 0.5;
            var r = Go(Cap(Fiber(L, a, "vac", "nonlinear", false), Vacuum()), Spec(Gauss(Lam, 12e-15, 1e-9), O("grid", O("auto", false, "n", 4096, "windowS", 2e-12))));
            var g = r.Output.Grid; var w = g.OmegaAbsolute; double w0 = g.OmegaCenter;
            var Si = r.Input.SpectralIntensity(); double smax = Si.Max();
            double beta1 = 1 / Cl + U11 * U11 * Cl / (2 * w0 * w0 * a * a);   // d/domega of omega/c - u^2 c / (2 omega a^2)
            Func<double, double> beta = x => MsGamma(2 * Math.PI * Cl / x, a, 1.45, U11).Real;
            var idx = Enumerable.Range(0, g.N).Where(i => Si[i] > 1e-6 * smax).ToArray();
            var rem = new double[idx.Length]; var phiA = new double[idx.Length]; double maxT = 0, maxPhi = 0;
            for (int k = 0; k < idx.Length; k++)
            {
                int i = idx[k];
                var ratio = r.Output.Ax[i] / r.Input.Ax[i];
                double T = ratio.Magnitude * ratio.Magnitude, Tms = Math.Exp(-2 * MsGamma(2 * Math.PI * Cl / w[i], a, 1.45, U11).Imaginary * L);
                maxT = Math.Max(maxT, Math.Abs(T - Tms) / Tms);
                phiA[k] = (beta(w[i]) - beta(w0) - beta1 * (w[i] - w0)) * L;
                rem[k] = (ratio * Complex.Exp(-Complex.ImaginaryOne * phiA[k])).Phase;
                maxPhi = Math.Max(maxPhi, Math.Abs(phiA[k]));
            }
            Assert.True(maxT < 1e-9, "transmission vs exp(-2 alpha L): " + maxT);
            Assert.True(maxPhi > 0.5, "the test needs a dispersive phase to resolve: " + maxPhi + " rad");
            // what is left is the frame's choice (a constant and the engine's numerical group delay): fit and remove a line in Omega
            var x = idx.Select(i => w[i] - w0).ToArray(); double n = x.Length, sx = x.Sum(), sy = rem.Sum(), sxx = x.Sum(v => v * v), sxy = x.Zip(rem, (p, q) => p * q).Sum();
            double slope = (n * sxy - sx * sy) / (n * sxx - sx * sx), icpt = (sy - slope * sx) / n;
            double res = x.Select((v, k) => Math.Abs(rem[k] - icpt - slope * v)).Max();
            Assert.True(res < 1e-6 * maxPhi, $"spectral phase vs MS beta(omega) L: residual {res} rad of {maxPhi} rad");
        }

        /// <summary>A_eff of the J0(u r / a) mode, 2 pi [int J0^2 r dr]^2 / int J0^4 r dr: 1.49717 a^2 for EH11, 1.14553 a^2 for EH12
        /// (quadrature with scipy, recorded in the test); the compiled fibre uses it when no area is given.</summary>
        [Test(Reference = "integral of the J0 mode profile (independent quadrature: 1.497169, 1.145533)", Tolerance = "1e-5")]
        public void EffectiveArea_OfTheJ0Mode()
        {
            Assert.True(Math.Abs(HollowCapillaryMode.AreaFactor(2.404825557695773) - 1.497169) < 1e-5, "EH11 " + HollowCapillaryMode.AreaFactor(2.404825557695773));
            Assert.True(Math.Abs(HollowCapillaryMode.AreaFactor(5.520078110286311) - 1.145533) < 1e-5, "EH12 " + HollowCapillaryMode.AreaFactor(5.520078110286311));
            var r = Go(Cap(Fiber(0.1, 100e-6, "Ar", "nonlinear", false)), Spec(Gauss(Lam, 30e-15, 1e-6)));
            Assert.True(r.Compiled.Elements[0].Notes.Any(s => s.Contains("A_eff 1.497 a^2")), string.Join(" | ", r.Compiled.Elements[0].Notes));
        }

        /// <summary>A gas fill keeps its physics: n2 from the gas (not silica's 2.6e-20), no vibrational silica Raman, the rotational
        /// response of a molecular gas, and ionisation through the gas (PPT) branch. Its beta2 is the gas's plus the waveguide term.</summary>
        [Test(Reference = "identity: the gas material's own n2 and rotational response; beta2 = beta2_gas + beta2_wg to first order in the waveguide term", Tolerance = "1e-12, 2e-3")]
        public void GasFill_KeepsGasNonlinearity_AndAddsWaveguideDispersion()
        {
            var mats = O("n2gas", O("gas", O("species", "N2", "pressureBar", 2.0)));
            var r = Go(Cap(Fiber(0.2, 125e-6, "n2gas"), mats), Spec(Gauss(Lam, 30e-15, 1e-6), O("physics", O("ionization", true))));
            var m = r.Compiled.Materials["fiber:f"]; var gas = r.Compiled.Materials["n2gas"];
            Assert.True(m.IsGas && m.GasSpecies == gas.GasSpecies && Math.Abs(m.GasPressureBar - 2.0) < 1e-12, "gas state carried");
            Assert.True(Math.Abs(m.N2 - gas.N2) <= 1e-12 * gas.N2 && gas.N2 < 1e-21, $"n2 {m.N2} vs gas {gas.N2}");
            Assert.True(m.Raman == null || m.RamanFraction == 0, "no silica Raman in a gas");
            Assert.True(m.Rotational != null && ReferenceEquals(m.Rotational, gas.Rotational), "rotational Raman of N2 kept");
            // beta2: total = gas + waveguide (the 1/n_gas cross term is 1e-3 of the waveguide term at 2 bar; tolerance 2e-3 of the total)
            double w = r.Compiled.Grid.OmegaCenter, h = w * 1e-3;
            Func<Materials.Material, double> b2 = mm => { var o = new[] { w - h, w, w + h }; var n = o.Select(mm.IndexAt).ToArray(); return (n[2] * o[2] - 2 * n[1] * o[1] + n[0] * o[0]) / (Cl * h * h); };
            double total = b2(m), sum = b2(gas) + HollowCapillaryMode.WaveguideBeta2(w, gas.IndexAt(w), 125e-6, U11);
            Assert.True(Math.Abs(total - sum) < 2e-3 * Math.Abs(total), $"beta2 {total * 1e30} vs {sum * 1e30} fs^2/m");
        }

        /// <summary>The published hollow-fibre compressor of Nisoli, De Silvestri and Svelto, Appl. Phys. Lett. 68, 2793 (1996): 140 fs,
        /// 660 uJ Ti:sapphire pulses through a 70 cm fused-silica capillary of 140 um bore filled with krypton at 2 atm, compressed to 10 fs
        /// with 240 uJ after the prisms. The pulse energies and durations are from the abstract; the bore, length and gas from the CLEO '96
        /// report in Laser Focus World (1 July 1996), not checked against the APL text; the 800 nm carrier is assumed (the sources say only
        /// Ti:sapphire). What the 1-D EH11 model must get right: the Kerr-only fibre throughput is the Marcatili-Schmeltzer transmission at
        /// the carrier (0.569, ideal coupling) to 3 %; with ionisation it stays above the published overall 240 / 660 = 0.36 (coupling and prisms); the
        /// broadened spectrum supports the published 10 fs. Known disagreement, recorded rather than tuned: the model's transform limit
        /// (about 2.5 fs with PPT ionisation) is four times shorter than the 10 fs measured; the input is 2.4 x the critical power and the
        /// coupled energy is not published (docs/reference/fibers.md#hollow-capillary).</summary>
        [Test(Slow = true, Reference = "Nisoli, De Silvestri & Svelto, Appl. Phys. Lett. 68, 2793 (1996): 140 fs, 660 uJ -> 10 fs, 240 uJ (Kr, 2 atm)", Tolerance = "transmission 3 %; TL <= 10 fs")]
        public void Nisoli1996_KryptonHollowFibre_Throughput_AndBandwidth()
        {
            var mats = O("kr", O("gas", O("species", "Kr", "pressureBar", 2.0265)));
            var el = O("id", "hf", "type", "fiber", "lengthM", 0.7, "material", "kr", "capillary", O("coreRadiusM", 70e-6));
            var pulse = O("shape", "gaussian", "centerWavelengthM", Lam, "durationFwhmS", 140e-15, "energyJ", 660e-6);
            var r = Go(Cap(el, mats), Spec(pulse, O("physics", O("ionization", true))));
            var m = r.Compiled.Materials["fiber:hf"]; double w0 = r.Compiled.Grid.OmegaCenter;
            var al = new double[1]; m.Attenuation.Evaluate(new[] { w0 }, al);
            double tMs = Math.Exp(-al[0] * 0.7);
            Assert.True(Math.Abs(tMs - 0.569) < 2e-3, "Marcatili-Schmeltzer transmission at the carrier " + tMs);
            double E0 = Results.PulseMetrics.Summarize(r.Input).EnergyJ;
            // without ionisation the only loss is the mode's: the broadened spectrum sees the loss of its own wavelengths (3 %)
            var kerr = Go(Cap(el, mats), Spec(pulse));
            double Tk = Results.PulseMetrics.Summarize(kerr.Output).EnergyJ / E0;
            Assert.True(Math.Abs(Tk - tMs) < 0.03 * tMs, $"Kerr-only throughput {Tk} vs Marcatili-Schmeltzer {tMs}");
            // with ionisation: more loss, still above the published overall throughput, and a spectrum that supports 10 fs
            var sOut = Results.PulseMetrics.Summarize(r.Output);
            double T = sOut.EnergyJ / E0;
            Assert.True(T > 240.0 / 660 && T < Tk, $"throughput with ionisation {T} (Kerr only {Tk}, published overall 0.36)");
            Assert.True(sOut.TransformLimitFwhmS <= 10e-15, "transform limit " + sOut.TransformLimitFwhmS * 1e15 + " fs");
        }

        /// <summary>The nonlinear coefficient of the gas-filled mode: a long, weak pulse through an argon capillary with loss gets the peak
        /// SPM phase gamma P0 L_eff, gamma = n2_gas omega0 / (c 1.497 a^2), L_eff = (1 - exp(-2 alpha L)) / (2 alpha) with the
        /// Marcatili-Schmeltzer power loss 2 alpha. Read from the output's temporal phase at the peak (dispersion negligible: L_D / L ~ 1e5).</summary>
        [Test(Reference = "SPM phase gamma P0 L_eff with gamma from the gas n2 and A_eff = 1.497 a^2 (EH11)", Tolerance = "0.5 %")]
        public void GasFill_SpmPhase_IsGammaP0Leff()
        {
            double a = 50e-6, L = 0.5, P0 = 2e8;
            var el = Fiber(L, a, "Ar", "selfSteepening", false);
            var pulse = O("shape", "gaussian", "centerWavelengthM", Lam, "durationFwhmS", 2e-12, "peakPowerW", P0);
            var r = Go(Cap(el), Spec(pulse, O("grid", O("auto", false, "n", 4096, "windowS", 40e-12), "stepper", O("tolerance", 1e-9))));
            var gas = r.Compiled.Materials["Ar"]; var m = r.Compiled.Materials["fiber:f"];
            double w0 = r.Compiled.Grid.OmegaCenter;
            var al = new double[1]; m.Attenuation.Evaluate(new[] { w0 }, al);
            double gamma = gas.N2 * w0 / (Cl * HollowCapillaryMode.AreaFactor(U11) * a * a), Leff = (1 - Math.Exp(-al[0] * L)) / al[0];
            var tin = r.Input.TemporalAx(); var tout = r.Output.TemporalAx();
            int k = 0; for (int i = 0; i < tout.Length; i++) if (tout[i].Magnitude > tout[k].Magnitude) k = i;
            int far = k + 400;    // 3.9 ps from the peak: |A|^2 = 2.5e-5 of P0, its SPM phase is negligible
            double dphi = (tout[k] / tin[k]).Phase - (tout[far] / tin[far]).Phase;
            dphi = Math.Atan2(Math.Sin(dphi), Math.Cos(dphi));
            double expect = gamma * P0 * Leff;
            Assert.True(expect > 0.3 && expect < 3, "test needs a resolvable phase: " + expect);
            Assert.True(Math.Abs(dphi - expect) < 5e-3 * expect, $"SPM phase {dphi} rad vs gamma P0 Leff {expect} rad");
        }

        /// <summary>"raman": false on a molecular gas fill switches off its rotational response too.</summary>
        [Test(Reference = "identity: raman false = no delayed response")]
        public void GasFill_RamanFalse_DropsRotational()
        {
            var r = Go(Cap(Fiber(0.1, 125e-6, "N2", "raman", false, "nonlinear", false)), Spec(Gauss(Lam, 30e-15, 1e-6)));
            Assert.True(r.Compiled.Materials["N2"].Rotational != null, "N2 has a rotational response");
            Assert.True(r.Compiled.Materials["fiber:f"].Rotational == null, "raman false keeps the rotational response");
        }

        /// <summary>Wrong inputs say what to fix: no gas, Taylor betas with a capillary, no radius, an unsupported mode, cladding below the gas.</summary>
        [Test(Reference = "input validation")]
        public void Errors_AreExplicit()
        {
            var p = Spec(Gauss(Lam, 30e-15, 1e-6));
            void Bad(JsonObject el, string expect, JsonObject mats = null)
            {
                try { Go(Cap(el, mats), p); throw new AssertionException("expected an error containing " + expect); }
                catch (Exception ex) when (!(ex is AssertionException)) { Assert.True(ex.Message.Contains(expect), ex.Message); }
            }
            Bad(O("id", "f", "type", "fiber", "lengthM", 1.0, "gamma", 1e-5, "capillary", O("coreRadiusM", 1e-4)), "needs the gas");
            Bad(Fiber(1.0, 1e-4, "Ar", "betasSkPerM", new[] { 0.0 }), "remove");
            Bad(O("id", "f", "type", "fiber", "lengthM", 1.0, "material", "Ar", "capillary", O("claddingIndex", 1.45)), "coreRadiusM");
            Bad(O("id", "f", "type", "fiber", "lengthM", 1.0, "material", "Ar", "capillary", O("coreRadiusM", 1e-4, "mode", "TE01")), "not supported");
            Bad(O("id", "f", "type", "fiber", "lengthM", 1.0, "material", "Ar", "capillary", O("coreRadiusM", 1e-4, "claddingIndex", 1.0)), "must exceed");
        }
    }
}
