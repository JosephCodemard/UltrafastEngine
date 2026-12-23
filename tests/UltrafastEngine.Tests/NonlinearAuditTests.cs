// NonlinearAuditTests.cs -- analytic checks of advertised nonlinear features that had none: two-photon absorption in the envelope model
// (I(L) = I0 / (1 + beta I0 L), compared through the transmitted energy of a Gaussian pulse), recombination of a prepared plasma (the
// exponential exp(-t / tau) and the two-body law rho0 / (1 + beta rho0 t)) and avalanche growth (rho0 exp(sigma I t / U) at a flat intensity,
// with the convergence of the forward-Euler integrator under step halving). The plasma tests drive PlasmaResponse.History directly.
// Further checks: chi(3) self- and cross-phase of two carriers in a crystal element (factor 2 for parallel fields, 2/3 for orthogonal ones),
// the carrier-resolved chi(2) time response (optical rectification, difference-frequency generation, phase mismatch, quasi-phase matching
// with and without a coherence length), and a higher-order Kerr response (n4 I^2, n6 I^3) written as a user time response.
using System;
using System.Collections.Generic;
using System.Linq;
using UltrafastEngine.Models;
using UltrafastEngine.Serialization;
using UltrafastEngine.Physics;
using UltrafastEngine.Results;
using UltrafastEngine.Specs;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Nonlinear audit (analytic checks)")]
    public class NonlinearAuditTests
    {
        private const double C = 2.99792458e8;

        // ------------------------------------------------------------------------------------- T1 two-photon absorption

        private static double TpaTransmission(double beta, double lengthM)
        {
            var o = O("format", "ultrafast-system", "version", 2, "name", "tpa", "materials", O("m", FlatMaterial(0.0, 1.45)));
            o.Set("elements", A(O("id", "plate", "type", "bulk", "material", "m", "lengthM", lengthM, "beam", O("kind", "constant", "areaM2", 1e-8))));
            var extra = O("physics", O("selfSteepening", false), "compute", O("backend", "cpu"),
                "overrides", A(O("target", "global", "property", "timeResponse", "mode", "add", "model", O("kind", "twoPhotonAbsorption", "beta", beta))));
            var r = Go(SystemDescription.FromJson(o), Spec(Gauss(800e-9, 50e-15, 1e-6), extra));
            return r.Output.TotalEnergyJ() / 1e-6;
        }

        /// <summary>Energy transmission of a Gaussian pulse of peak intensity i0 when every instant follows I0 / (1 + beta I0 L) (midpoint rule).</summary>
        private static double AnalyticTpaTransmission(double beta, double lengthM, double i0, double fwhm)
        {
            double s = fwhm / (2 * Math.Sqrt(2 * Math.Log(2))), dt = s / 200, num = 0, den = 0;
            for (double t = -12 * s; t <= 12 * s; t += dt)
            {
                double I = i0 * Math.Exp(-t * t / (2 * s * s));
                den += I; num += I / (1 + beta * I * lengthM);
            }
            return num / den;
        }

        [Test(Reference = "plane-wave two-photon absorption dI/dz = -beta I^2: I(L) = I0 / (1 + beta I0 L), integrated over the Gaussian pulse (dispersionless, n2 = 0)", Tolerance = "2e-3 (transmitted energy)")]
        public void TwoPhotonAbsorption_GaussianPulse_MatchesTheAnalyticTransmission()
        {
            double fwhm = 50e-15, i0 = 2 * Math.Sqrt(Math.Log(2) / Math.PI) * 1e-6 / fwhm / 1e-8;   // peak intensity of 1 uJ on 1e-8 m^2
            foreach (double bl in new[] { 0.3, 1.0, 3.0 })
            {
                double beta = bl / (i0 * 1e-5);
                double t = TpaTransmission(beta, 1e-5);
                Assert.Less(t, 0.95, "beta I0 L = " + bl + " absorbs");
                Assert.Close(AnalyticTpaTransmission(beta, 1e-5, i0, fwhm), t, 2e-3, 0, "transmission at beta I0 L = " + bl);
            }
        }

        // ------------------------------------------------------------------------------------- T5 / T6 plasma without light, with avalanche

        private static ResponseContext Flat(double intensity, int n, double dt) 
        {
            var t = new double[n]; var I = new double[n];
            for (int i = 0; i < n; i++) { t[i] = i * dt; I[i] = intensity; }
            return new ResponseContext { T = t, TLab = (double[])t.Clone(), Intensity = I, InstantIntensity = I, Omega0 = 2 * Math.PI * C / 800e-9, N0 = double.NaN };
        }

        private static PlasmaResponse Seeded(double rho0, bool avalanche, RateIntegrator integrator)
        {
            var p = new PlasmaResponse { Avalanche = avalanche, N0 = 1.45, InitialDensityM3 = rho0, Integrator = integrator, SkipNegligible = false };
            p.Channels.Add(new PlasmaResponse.Channel { Name = "m", Rate = new MpiRate(0, 3, 6), DensityM3 = 1e28 });   // never ionises: sigma_K = 0
            return p;
        }

        private static double[] Run(PlasmaResponse p, ResponseContext ctx) { var rho = new double[ctx.N]; p.History(ctx, rho, new double[ctx.N]); return rho; }

        [Test(Reference = "exponential recombination d rho / dt = -rho / tau: rho(t) = rho0 exp(-t / tau)", Tolerance = "5e-8 (RK4 global error (h/tau)^4 t/(120 tau) = 2e-8 at 5 tau, checked to 10 tau)")]
        public void Recombination_FirstOrder_DecaysAsAnExponential()
        {
            double tau = 100e-15, rho0 = 1e24; int n = 801; double dt = tau / 40;
            var p = Seeded(rho0, false, RateIntegrator.Rk4); p.RecombinationTimeS = tau;
            var rho = Run(p, Flat(0, n, dt));
            foreach (int i in new[] { 40, 100, 200, 400 })
                Assert.Close(rho0 * Math.Exp(-i * dt / tau), rho[i], 5e-8, 0, "rho at t = " + (i * dt / tau) + " tau");
        }

        [Test(Reference = "two-body recombination d rho / dt = -beta rho^2: rho(t) = rho0 / (1 + beta rho0 t)", Tolerance = "1e-8 (RK4, 40 samples per decay time)")]
        public void Recombination_TwoBody_FollowsTheHyperbolicLaw()
        {
            double rho0 = 1e24, t1 = 100e-15, beta = 1 / (rho0 * t1); int n = 801; double dt = t1 / 40;
            var p = Seeded(rho0, false, RateIntegrator.Rk4); p.RecombinationBetaM3PerS = beta;
            var rho = Run(p, Flat(0, n, dt));
            foreach (int i in new[] { 40, 200, 400, 800 })
                Assert.Close(rho0 / (1 + beta * rho0 * i * dt), rho[i], 1e-8, 0, "rho at t = " + (i * dt / t1) + " / (beta rho0)");
        }

        [Test(Reference = "avalanche d rho / dt = sigma I rho / U (sigma = PlasmaResponse.AvalancheCrossSection): rho(t) = rho0 exp(sigma I t / U) at a flat intensity", Tolerance = "1e-8 (RK4); Euler error halves with the step")]
        public void Avalanche_FlatIntensity_GrowsExponentiallyAndConvergesWithTheStep()
        {
            double rho0 = 1e20, w0 = 2 * Math.PI * C / 800e-9, T = 100e-15;
            var probe = Seeded(rho0, true, RateIntegrator.Rk4);
            double sigma = probe.AvalancheCrossSection(w0, 1.45), u = probe.Channels[0].Rate.EnergyJ;
            double I = 2.0 * u / (sigma * T);                       // sigma I T / U = 2: the density grows by e^2
            double exact = rho0 * Math.Exp(2);
            // RK4
            int n = 201; double dt = T / (n - 1);
            Assert.Close(exact, Run(probe, Flat(I, n, dt))[n - 1], 1e-8, 0, "RK4 final density");
            // Euler: first order, so halving the step halves the error
            double[] err = new double[3]; int[] ns = { 201, 401, 801 };
            for (int k = 0; k < 3; k++)
            {
                var p = Seeded(rho0, true, RateIntegrator.Euler);
                double h = T / (ns[k] - 1);
                err[k] = Math.Abs(Run(p, Flat(I, ns[k], h))[ns[k] - 1] - exact) / exact;
            }
            Assert.Less(err[1], 0.55 * err[0], "error at dt/2 against dt: " + err[0] + " -> " + err[1]);
            Assert.Less(err[2], 0.55 * err[1], "error at dt/4 against dt/2: " + err[1] + " -> " + err[2]);
            Assert.Less(err[2], 5e-3, "Euler error at 800 steps");
        }

        // ------------------------------------------------------------------------------------- T2 chi(3) SPM and XPM of two carriers in a crystal

        private const double Eps0 = 8.8541878128e-12;

        /// <summary>A dispersion-free crystal with n_o = n_e (no walk-off between the polarisations) and a negligible chi(2): only the chi(3) terms act.</summary>
        private static JsonObject Inert() => O("name", "inert", "no", O("kind", "constant", "value", 1.7), "ne", O("kind", "constant", "value", 1.7), "deffPmPerV", 1e-9, "n2", 0.0);

        /// <summary>Phase (rad) of the named output field at t = 0 of a crystal with chi(3) only: signal main at 1550 nm, pump aux at 1030 nm, both 1 ps, 100 um radius.</summary>
        private static double CrystalPhase(string type, string output, double signalJ, double pumpJ, double n2, double lengthM, double pumpRadiusM = 0)
        {
            double w = 100e-6;
            var aux = A(O("role", "pump", "pulse", Gauss(1030e-9, 1e-12, pumpJ), "beam", O("kind", "gaussian", "radiusM", pumpRadiusM > 0 ? pumpRadiusM : w), "delayS", 0.0));
            var el = O("id", "x", "type", "crystal", "crystal", Inert(), "lengthM", lengthM, "cut", O("thetaDeg", 90, "phiDeg", 0),
                "interaction", O("process", "opa", "type", type), "overlap", O("model", "planeWave", "radiusM", w), "chi3", true, "n2", n2, "aux", aux, "output", output,
                "fourWaveMixing", false);   // self- and cross-phase only: with no dispersion 2 w_signal - w_pump (near the idler) is phase matched
            if (pumpRadiusM > 0)   // unequal radii: each field its own mode area (planeWave gives all fields one radius)
            {
                el.Set("overlap", O("model", "gaussian"));
                el.Set("beam", O("kind", "constant", "areaM2", Math.PI * w * w / 2));
            }
            var r = Go(Sys(el), Spec(Gauss(1550e-9, 1e-12, signalJ), O("physics", O("selfSteepening", false))));
            var t = r.Output.TemporalAx(); var ty = r.Output.TemporalAy(); var tt = r.Output.Grid.Time;
            int k = Enumerable.Range(0, t.Length).OrderBy(i => Math.Abs(tt[i])).First();
            return (t[k].Magnitude >= ty[k].Magnitude ? t[k] : ty[k]).Phase;   // the orthogonal wave of a type-I crystal leaves in y
        }

        private static double Wrap(double x) => Math.Atan2(Math.Sin(x), Math.Cos(x));

        /// <summary>Peak power of a Gaussian pulse of FWHM fwhm and energy e.</summary>
        private static double GaussPeakW(double e, double fwhm) => e * Math.Sqrt(4 * Math.Log(2) / Math.PI) / fwhm;

        [Test(Reference = "chi(3) of Gaussian modes: phi_a = (omega_a / c) n2 L [P_a / (pi w_a^2 / 2) + f P_b / (pi (w_a^2 + w_b^2) / 4)] at the common peak (1/A = 2 int u_a^2 u_b^2 dA; equal radii: the bulk vector Kerr with both intensities P / (pi w^2 / 2)), f = 2 for fields of one polarisation (Agrawal, Nonlinear Fiber Optics, XPM factor 2) and 2/3 for orthogonal ones (isotropic chi(3))", Tolerance = "1e-3 of each phase (undepleted, dispersion-free, equal radii and w_pump = 2 w_signal)")]
        public void Crystal_Chi3_SelfAndCrossPhaseOfTwoCarriers_FollowTheFactorTwoAndTwoThirds()
        {
            double w = 100e-6, T = 1e-12, L = 5e-3, n2 = 4e-19, eS = 1e-6, eP = 2e-6, tiny = 1e-15;
            double pS = GaussPeakW(eS, T), pP = GaussPeakW(eP, T), area = Math.PI * w * w / 2;
            double kS = 2 * Math.PI / 1550e-9, kP = 2 * Math.PI / 1030e-9;
            foreach (var (type, f) in new[] { ("0", 2.0), ("1", 2.0 / 3.0) })
            {
                double baseS = CrystalPhase(type, "signal", tiny, tiny, n2, L);
                double spm = Wrap(CrystalPhase(type, "signal", eS, tiny, n2, L) - baseS);
                double both = Wrap(CrystalPhase(type, "signal", eS, eP, n2, L) - baseS);
                double spmExpected = kS * n2 * L * pS / area;
                double xpmExpected = kS * n2 * L * f * pP / area;
                Assert.Greater(spmExpected, 0.05, "measurable SPM phase");
                Assert.Close(spmExpected, spm, 1e-3, 0, "signal self-phase, type " + type);
                Assert.Close(xpmExpected, both - spm, 1e-3, 0, "signal cross-phase from the pump, factor " + f + ", type " + type);
                double baseP = CrystalPhase(type, "pump", tiny, tiny, n2, L);
                double spmP = Wrap(CrystalPhase(type, "pump", tiny, eP, n2, L) - baseP);
                double bothP = Wrap(CrystalPhase(type, "pump", eS, eP, n2, L) - baseP);
                Assert.Close(kP * n2 * L * pP / area, spmP, 1e-3, 0, "pump self-phase, type " + type);
                Assert.Close(kP * n2 * L * f * pS / area, bothP - spmP, 1e-3, 0, "pump cross-phase from the signal, factor " + f + ", type " + type);
            }
            // w_pump = 2 w_signal: each self-phase keeps its own pi w^2 / 2, the cross-phase uses pi (w_a^2 + w_b^2) / 4
            double cross = Math.PI * 5 * w * w / 4;
            double b0 = CrystalPhase("0", "signal", tiny, tiny, n2, L, 2 * w);
            double spm2 = Wrap(CrystalPhase("0", "signal", eS, tiny, n2, L, 2 * w) - b0);
            double both2 = Wrap(CrystalPhase("0", "signal", eS, eP, n2, L, 2 * w) - b0);
            Assert.Close(kS * n2 * L * pS / area, spm2, 1e-3, 0, "signal self-phase with a wider pump");
            Assert.Close(kS * n2 * L * 2 * pP / cross, both2 - spm2, 1e-3, 0, "signal cross-phase, radii w and 2w");
        }

// ------------------------------------------------------------------------------------- T4 higher-order Kerr as a user time response

        private static double HigherKerrPhase(double n2, string expr, double energyJ, double areaM2, double lengthM)
        {
            var o = O("format", "ultrafast-system", "version", 2, "name", "highkerr", "materials", O("m", FlatMaterial(n2, 1.45)));
            o.Set("elements", A(O("id", "plate", "type", "bulk", "material", "m", "lengthM", lengthM, "beam", O("kind", "constant", "areaM2", areaM2))));
            var ov = new List<JsonValue>();
            if (expr != null)
                ov.Add(O("target", "global", "property", "timeResponse", "mode", "add",
                    "model", O("kind", "expression", "expr", expr, "params", O("n4", -2e-37, "n6", 6e-54))));
            var extra = O("physics", O("selfSteepening", false, "raman", false), "compute", O("backend", "cpu"));
            if (ov.Count > 0) extra.Set("overrides", new JsonArray(ov.ToArray()));
            var pulse = O("shape", "superGaussian", "order", 8, "centerWavelengthM", 800e-9, "durationFwhmS", 200e-15, "energyJ", energyJ);
            var r = Go(SystemDescription.FromJson(o), Spec(pulse, extra));
            var t = r.Output.TemporalAx(); var tt = r.Output.Grid.Time;
            int k = Enumerable.Range(0, t.Length).OrderBy(i => Math.Abs(tt[i])).First();
            return t[k].Phase;
        }

        [Test(Reference = "dispersion-free plane wave: phi = k0 L (n2 I + n4 I^2 + n6 I^3) at the centre of a flat-top pulse (k0 = 2 pi / lambda0), the n4 and n6 terms written as a user time response", Tolerance = "1e-5 relative to each phase (dispersion-free: the only error is the step control, tolerance 1e-6)")]
        public void HigherOrderKerr_UserResponse_GivesTheClosedFormPhaseOfAFlatTopPulse()
        {
            double n2 = 3e-20, n4 = -2e-37, n6 = 6e-54, area = 1e-8, L = 1e-5, lam = 800e-9, k0 = 2 * Math.PI / lam;
            double eHi = 1e-4, eLo = 1e-14;
            // peak intensity read from the engine's own input field
            var o = O("format", "ultrafast-system", "version", 2, "name", "x", "materials", O("m", FlatMaterial(n2, 1.45)));
            o.Set("elements", A(O("id", "plate", "type", "bulk", "material", "m", "lengthM", L, "beam", O("kind", "constant", "areaM2", area))));
            var pulse = O("shape", "superGaussian", "order", 8, "centerWavelengthM", lam, "durationFwhmS", 200e-15, "energyJ", eHi);
            var rIn = Go(SystemDescription.FromJson(o), Spec(pulse, O("physics", O("selfSteepening", false, "raman", false))));
            var ti = rIn.Input.TemporalAx(); var tg = rIn.Input.Grid.Time;
            int k0i = Enumerable.Range(0, ti.Length).OrderBy(i => Math.Abs(tg[i])).First();
            double I0 = ti[k0i].Magnitude * ti[k0i].Magnitude / area;
            double baseline = HigherKerrPhase(n2, null, eLo, area, L);
            double p2 = Wrap(HigherKerrPhase(n2, null, eHi, area, L) - baseline);
            double p24 = Wrap(HigherKerrPhase(n2, "n4*I^2", eHi, area, L) - baseline);
            double p246 = Wrap(HigherKerrPhase(n2, "n4*I^2 + n6*I^3", eHi, area, L) - baseline);
            Assert.Close(k0 * L * n2 * I0, p2, 1e-5, 0, "n2 alone");
            Assert.Close(k0 * L * (n2 * I0 + n4 * I0 * I0), p24, 1e-5, 0, "n2 + n4");
            Assert.Close(k0 * L * (n2 * I0 + n4 * I0 * I0 + n6 * I0 * I0 * I0), p246, 1e-5, 0, "n2 + n4 + n6");
            Assert.Greater(Math.Abs(p24 - p2), 0.02, "the n4 term matters");
            Assert.Greater(Math.Abs(p246 - p24), 0.02, "the n6 term matters");
        }

        // ------------------------------------------------------------------------------------- T3 carrier-resolved chi(2): rectification, DFG, QPM

        /// <summary>Energy (J) booked below the envelope band by a bulk element with the chi(2) time response, with a constant or dispersive index.</summary>
        private static double LowFrequencyJ(JsonObject pulse, string indexExpr, double lengthM, double areaM2, double deffPm, double periodM, out RunResult result, double stepTolerance = 1e-6)
        {
            var mat = indexExpr == null ? FlatMaterial(0.0, 2.0) : O("index", O("kind", "expression", "expr", indexExpr), "n2", 0.0);
            var chi2 = O("kind", "chi2", "deffPmPerV", deffPm);
            if (periodM > 0) chi2.Set("periodM", periodM);
            var o = O("format", "ultrafast-system", "version", 2, "name", "chi2", "materials", O("m", mat));
            o.Set("elements", A(O("id", "x", "type", "bulk", "material", "m", "lengthM", lengthM, "beam", O("kind", "constant", "areaM2", areaM2), "timeResponse", chi2)));
            result = Go(SystemDescription.FromJson(o), Spec(pulse, O("physics", O("fieldMode", "carrier", "raman", false, "selfSteepening", true),
                "grid", O("n", 4096, "windowS", 20e-12), "compute", O("backend", "cpu"), "stepper", O("tolerance", stepTolerance))));
            return result.Records[0].LossJ.TryGetValue("low frequencies (out of band)", out double j) ? j : 0.0;
        }

        /// <summary>The engine's chi(2) coupling: Delta n = kappa e with e in sqrt(W), kappa = d / (n0 sqrt(n0 c eps0 A)).</summary>
        private static double Kappa(double deffPm, double n0, double areaM2) => deffPm * 1e-12 / n0 / Math.Sqrt(n0 * C * Eps0 * areaM2);

        /// <summary>Two Gaussian lines (transform-limited, intensity FWHM fwhm, in frequency) with the given energies as a measured spectrum.</summary>
        private static JsonObject TwoLinePulse(double lamA, double eA, double lamB, double eB, double fwhm, double centerM)
        {
            double sig = 4 * Math.Log(2) / fwhm / (2 * Math.Sqrt(2 * Math.Log(2)));   // omega rms of the intensity spectrum
            var wl = new List<double>(); var inten = new List<double>();
            foreach (var (lam, e) in new[] { (Math.Max(lamA, lamB), lamA > lamB ? eA : eB), (Math.Min(lamA, lamB), lamA > lamB ? eB : eA) })
            {
                double w0 = 2 * Math.PI * C / lam, dl = 2 * Math.PI * C / (w0 * w0) * sig * 6, wlo = lam - dl;
                for (int i = 0; i <= 600; i++)
                {
                    double l = lam - dl + 2 * dl * i / 600, w = 2 * Math.PI * C / l;
                    wl.Add(l); inten.Add(e * Math.Exp(-0.5 * Math.Pow((w - w0) / sig, 2)) / (l * l));
                }
            }
            var order = Enumerable.Range(0, wl.Count).OrderBy(i => wl[i]).ToArray();
            return O("centerWavelengthM", centerM, "energyJ", eA + eB,
                "spectrum", O("wavelengthsM", order.Select(i => wl[i]).ToArray(), "intensity", order.Select(i => inten[i]).ToArray()));
        }

        /// <summary>Energy of the line below / above the midpoint frequency, from the engine's own input spectrum.</summary>
        private static (double lowJ, double highJ) LineEnergies(RunResult r, double wMid)
        {
            var g = r.Input.Grid; var s = r.Input.SpectralIntensity(); double lo = 0, hi = 0;
            for (int i = 0; i < g.N; i++) { if (g.OmegaAbsolute[i] < wMid) lo += s[i]; else hi += s[i]; }
            double tot = r.Input.TotalEnergyJ();
            return (tot * lo / (lo + hi), tot * hi / (lo + hi));
        }

        [Test(Reference = "optical rectification, undepleted and phase matched: the low-frequency field is e_low(t) = -(kappa L / c) dP/dt (P the pulse power, kappa = d_eff / (n0 sqrt(n0 c eps0 A))), so its energy is (kappa L / c)^2 integral (dP/dt)^2 dt", Tolerance = "1e-3 (measured 4.7e-4; the error is second order in the drive and falls as L^2: 1.9e-3 at twice the length)")]
        public void OpticalRectification_Gaussian_MatchesTheDerivativeOfThePowerLaw()
        {
            double T = 1e-12, E = 2e-6, A0 = 1e-10, L = 1e-3, d = 2.0, n0 = 2.0;
            double e = LowFrequencyJ(Gauss(1.03e-6, T, E), null, L, A0, d, 0, out var r);
            double p0 = GaussPeakW(r.Input.TotalEnergyJ(), T), sg = T / (4 * Math.Sqrt(Math.Log(2)));
            double dP2 = Math.Pow(8 * Math.Log(2) / (T * T), 2) * p0 * p0 * sg * sg * sg * Math.Sqrt(2 * Math.PI);
            double expected = Math.Pow(Kappa(d, n0, A0) * L / C, 2) * dP2;
            Assert.Greater(e, 0.0, "rectified light is booked");
            Assert.Close(expected, e, 1e-3, 0, "rectified energy");
        }

        [Test(Reference = "difference-frequency generation, undepleted and phase matched: a_i = i sqrt(2) (omega_i kappa L / c) a_p a_s*, so E_i = 2 (omega_i kappa L / c)^2 E_p E_s sqrt(2 ln2 / pi) / T for two Gaussian pulses of FWHM T that overlap", Tolerance = "2e-3 (measured 6e-4 at this length; the error is the depletion of the pump and signal, which falls as L^2: 1.3 % at 4 times the length, 13 % at 20 times)")]
        public void DifferenceFrequency_PhaseMatched_MatchesTheUndepletedIdlerEnergy()
        {
            double T = 1e-12, L = 5e-6, A0 = 1e-10, d = 2.0, n0 = 2.0, lp = 900e-9, ls = 1200e-9;
            double wi = 2 * Math.PI * C * (1 / lp - 1 / ls);
            var pulse = TwoLinePulse(lp, 2e-6, ls, 1e-6, T, 1030e-9);
            double low = LowFrequencyJ(pulse, null, L, A0, d, 0, out var r);
            var (es, ep) = LineEnergies(r, 2 * Math.PI * C / 1050e-9);
            double idler = 2 * Math.Pow(wi * Kappa(d, n0, A0) * L / C, 2) * ep * es * Math.Sqrt(2 * Math.Log(2) / Math.PI) / T;
            Assert.Close(idler, low, 3e-3, 0, "idler energy (rectification of the two pulses is 1e-5 of it)");
        }

        [Test(Reference = "periodM in a medium without mismatch: the coupling changes sign every half period, so the idler amplitude is proportional to the integral of sign(sin(2 pi z / period)) over the length: L = 1.5 periods leaves a third of the unflipped amplitude (energy 1/9) and L = 1 period leaves none", Tolerance = "1e-4 of the fraction at 1.5 periods and 1e-4 absolute at one period (measured 4e-6 and 0 with the step tolerance 1e-9; at the default 1e-6 the steps that straddle a domain wall leave 4 %)")]
        public void QuasiPhaseMatching_WithoutMismatch_IntegratesTheSignFlips()
        {
            double T = 1e-12, A0 = 1e-10, d = 2.0, n0 = 2.0, lp = 900e-9, ls = 1200e-9, period = 4e-6;
            double wi = 2 * Math.PI * C * (1 / lp - 1 / ls);
            var pulse = TwoLinePulse(lp, 2e-6, ls, 1e-6, T, 1030e-9);
            foreach (var (n, frac, tol) in new[] { (1.5, 1.0 / 9.0, 1e-4), (1.0, 0.0, 1e-4) })
            {
                double L = n * period;
                double low = LowFrequencyJ(pulse, null, L, A0, d, period, out var r, 1e-9);
                var (es, ep) = LineEnergies(r, 2 * Math.PI * C / 1050e-9);
                double flat = 2 * Math.Pow(wi * Kappa(d, n0, A0) * L / C, 2) * ep * es * Math.Sqrt(2 * Math.Log(2) / Math.PI) / T;
                Assert.Close(frac, low / flat, tol, tol, "idler energy over " + n + " periods, as a fraction of the unflipped energy");
            }
        }

        private const string DispersiveIndex = "2 + 0.02 / lambda_um^2";

        /// <summary>dk = k_p - k_s - k_i of 900 nm + 1200 nm -> 3600 nm, k = 2 pi n / lambda at each wave's own wavelength.</summary>
        private static double DispersiveDk()
        {
            double lp = 900e-9, ls = 1200e-9, li = 1 / (1 / lp - 1 / ls);
            Func<double, double> k = l => 2 * Math.PI * (2 + 0.02 / (l * l * 1e12)) / l;
            return k(lp) - k(ls) - k(li);
        }

        /// <summary>Idler energy of 900 nm + 1200 nm in the dispersive medium (n = 2 + 0.02 / lambda_um^2), over the phase-matched energy of the same length
        /// with the index at 1030 nm (the engine's coupling uses it), and dk = k_p - k_s - k_i from each wave's own index.</summary>
        private static double DispersiveDfgRatio(double lengthM, double periodM, double stepTolerance)
        {
            double T = 1e-12, A0 = 1e-10, d = 0.2, lp = 900e-9, ls = 1200e-9, li = 1 / (1 / lp - 1 / ls);
            double wi = 2 * Math.PI * C * (1 / lp - 1 / ls);
            var pulse = TwoLinePulse(lp, 2e-6, ls, 1e-6, T, 1030e-9);
            double low = LowFrequencyJ(pulse, DispersiveIndex, lengthM, A0, d, periodM, out var r, stepTolerance);
            var (es, ep) = LineEnergies(r, 2 * Math.PI * C / 1050e-9);
            double n0 = 2 + 0.02 / 1.03 / 1.03;
            double matched = 2 * Math.Pow(wi * Kappa(d, n0, A0) * lengthM / C, 2) * ep * es * Math.Sqrt(2 * Math.Log(2) / Math.PI) / T;
            return low / matched;
        }

        [Test(Reference = "difference-frequency generation in a dispersive medium, undepleted: the idler energy is its phase-matched value times sinc^2(dk L / 2), dk = k_p - k_s - k_i with k = 2 pi n(lambda) / lambda at each wave's own wavelength (n = 2 + 0.02 / lambda_um^2, 900 nm + 1200 nm -> 3600 nm; dk = 9.7e4 /m)", Tolerance = "1e-3 relative plus 1e-3 absolute (measured 3e-5, 2e-5 and 3e-4 of the ratio, d_eff = 0.2 pm/V so the depletion is below 1e-3; at 2 pm/V the ratio is 0.4 % off at 2.4 and 2 % at 0.8, the L^2 depletion)")]
        public void DifferenceFrequency_Dispersive_FollowsSincSquaredOfTheMismatch()
        {
            foreach (double x in new[] { 0.8, 1.6, 2.4 })
            {
                double dk = DispersiveDk();
                double L = 2 * x / dk, sinc = Math.Pow(Math.Sin(x) / x, 2);
                double ratio = DispersiveDfgRatio(L, 0, 1e-7);
                Assert.Close(sinc, ratio, 1e-3, 1e-3, "idler energy over the phase-matched value at dk L / 2 = " + x);
            }
        }

        [Test(Reference = "first-order quasi-phase matching of difference-frequency generation in a dispersive medium (periodM = 2 pi / dk, a full period of the sign flip): the effective coefficient is 2 / pi of d_eff, so the idler energy is 4 / pi^2 of the phase-matched flat-medium value; a period 1.4 times longer (the old, wrong resonance) gives far less", Tolerance = "3e-3 relative over 4 periods (measured 5e-4; the non-resonant terms vanish over whole periods, the rest is depletion at d_eff = 0.2 pm/V; step tolerance 1e-9 resolves the domain walls)")]
        public void QuasiPhaseMatching_Dispersive_FirstOrderIsFourOverPiSquared()
        {
            double dk = DispersiveDk(), period = 2 * Math.PI / dk;
            double ratio = DispersiveDfgRatio(4 * period, period, 1e-9);
            Assert.Close(4 / (Math.PI * Math.PI), ratio, 3e-3, 0, "first-order QPM energy over the phase-matched value");
            double off = DispersiveDfgRatio(4 * period * 1.4, period * 1.4, 1e-9);
            Assert.Greater(ratio, 5 * off, "the textbook period is the resonance, 1.4 times the period is not");
        }
    }
}
