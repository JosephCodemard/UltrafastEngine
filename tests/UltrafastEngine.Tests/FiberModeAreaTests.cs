// FiberModeAreaTests: the fibre's frequency-dependent effective area (Laegsgaard form) and its user-set shock time (WP P10).
// Classes: FiberModeAreaTests. Checks: a constant table equals today's constant area; photon number is conserved with a strongly
// varying A_eff(omega); the user shock time moves the intensity peak and steepens the trailing edge as the dispersionless
// kinematic (Hopf) solution, whose breaking distance is the Anderson-Lisak shock distance; a linear A_eff slope a = dlnA/dw gives
// the derived steepening time 1/w0 - a/3; the Dudley et al. benchmark with its published shock time 0.56 fs.
using System;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Pulses;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    /// <summary>Frequency-dependent effective area and user-set shock time of the <c>fiber</c> element (docs/reference/fibers.md).</summary>
    [TestArea("Fibres: frequency-dependent effective area and shock time")]
    public class FiberModeAreaTests
    {
        private const double Lam = 1550e-9;

        private static SystemDescription Fib(JsonObject el)
        {
            var o = O("format", "ultrafast-system", "version", 2, "name", "f");
            o.Set("elements", new JsonArray(new JsonValue[] { el }));
            return SystemDescription.FromJson(o);
        }

        private static RunResult Run(JsonObject el, JsonObject pulse, int n, double windowS, double tol = 1e-9)
            => Go(Fib(el), Spec(pulse, O("grid", O("auto", false, "n", n, "windowS", windowS), "stepper", O("tolerance", tol))));

        private static double MaxDiff(Complex[] a, Complex[] b)
        {
            double m = 0, s = 0;
            for (int i = 0; i < a.Length; i++) { m = Math.Max(m, (a[i] - b[i]).Magnitude); s = Math.Max(s, a[i].Magnitude); }
            return m / s;
        }

        private static double PhotonNumber(PulseField p)
        {
            double s = 0; var w = p.Grid.OmegaAbsolute;
            for (int i = 0; i < p.Ax.Length; i++) if (w[i] > 0) s += (p.Ax[i].Real * p.Ax[i].Real + p.Ax[i].Imaginary * p.Ax[i].Imaginary) / w[i];
            return s;
        }

        /// <summary>Time of the intensity peak (parabola through the three highest samples).</summary>
        private static double PeakTime(PulseField p)
        {
            var a = p.TemporalAx(); var t = p.Grid.Time;
            var P = a.Select(c => c.Real * c.Real + c.Imaginary * c.Imaginary).ToArray();
            int k = 1; for (int i = 1; i < P.Length - 1; i++) if (P[i] > P[k]) k = i;
            double d = (P[k - 1] - P[k + 1]) / (2 * (P[k - 1] - 2 * P[k] + P[k + 1]));
            return t[k] + d * (t[1] - t[0]);
        }

        private static double MaxSlope(PulseField p)
        {
            var a = p.TemporalAx(); double dt = p.Grid.DTime, m = 0;
            var P = a.Select(c => c.Real * c.Real + c.Imaginary * c.Imaginary).ToArray();
            for (int i = 1; i < P.Length - 1; i++) m = Math.Max(m, Math.Abs(P[i + 1] - P[i - 1]) / (2 * dt));
            return m;
        }

        // the dispersionless, Raman-free fibre of the shock tests: gamma 0.01 /(W m), 1.55 m (0.6 of the shock distance below)
        private static JsonObject Flat(double lengthM, params object[] extra)
        {
            var el = O("id", "f", "type", "fiber", "lengthM", lengthM, "betasSkPerM", new[] { 0.0 }, "gamma", 0.01, "raman", "none");
            foreach (var p in O(extra)) el.Set(p.Key, p.Value);
            return el;
        }

        private const double P0 = 1000, T0 = 200e-15, Gamma = 0.01;   // P(t) = P0 exp(-t^2/T0^2)
        private static JsonObject GaussP() => O("shape", "gaussian", "centerWavelengthM", Lam, "durationFwhmS", 2 * Math.Sqrt(Math.Log(2)) * T0, "peakPowerW", P0);

        /// <summary>A table with the same area at every wavelength is the constant area: every Laegsgaard weight is exactly 1, so the run
        /// is today's to rounding (acceptance 1e-12). A shock time set to 1/omega0 is the default factor omega/omega0 written as 1 + tau Omega.</summary>
        [Test(Reference = "identity: A_eff(w) = const and tau = 1/w0 are the default model", Tolerance = "1e-12, 1e-10")]
        public void ConstantAreaTable_AndShockTimeOneOverOmega0_EqualTheDefault()
        {
            var pulse = O("shape", "sech2", "centerWavelengthM", Lam, "durationFwhmS", 100e-15, "peakPowerW", 2000.0);
            JsonObject Fiber(params object[] kv)
            {
                var el = O("id", "f", "type", "fiber", "lengthM", 0.5, "betasPsKm", new[] { -20.0, 0.1 }, "n2", 2.6e-20, "raman", "silica");
                foreach (var p in O(kv)) el.Set(p.Key, p.Value);
                return el;
            }
            var a0 = Run(Fiber("effectiveAreaM2", 50e-12), pulse, 4096, 10e-12);
            var a1 = Run(Fiber("effectiveArea", O("wavelengthsM", new[] { 1000e-9, 1550e-9, 2500e-9 }, "areasM2", new[] { 50e-12, 50e-12, 50e-12 })), pulse, 4096, 10e-12);
            double d1 = MaxDiff(a0.Output.Ax, a1.Output.Ax);
            Assert.Less(d1, 1e-12, "constant effectiveArea table against effectiveAreaM2");
            var a2 = Run(Fiber("effectiveAreaM2", 50e-12, "shockTimeS", Lam / (2 * Math.PI * C)), pulse, 4096, 10e-12);
            double d2 = MaxDiff(a0.Output.Ax, a2.Output.Ax);
            Assert.Less(d2, 1e-10, "shockTimeS = 1/omega0 against the default self-steepening");
            Assert.Greater(MaxDiff(a0.Input.Ax, a0.Output.Ax), 0.1, "the fibre is strongly nonlinear (the comparison is not trivial)");
        }

        /// <summary>The Laegsgaard form conserves the photon number sum |A(w)|^2 / w without loss, whatever A_eff(omega), Raman included
        /// (d/dz sum |C|^2/(w g) = 2 Re(i gamma0/w0 int C* F^-1{F{C (h * |C|^2)}} dt) = 0 for a real response h, with g = sqrt(A0/A)): a
        /// higher-order soliton with Blow-Wood Raman in a fibre whose area doubles across the spectrum keeps it to the stepper's accuracy
        /// (1e-6), and the output differs from the constant-area run.</summary>
        [Test(Reference = "Laegsgaard, Opt. Express 15, 16110 (2007): photon-number-conserving pseudo-field form", Tolerance = "1e-6")]
        public void PhotonNumber_IsConserved_WithAStronglyVaryingEffectiveArea()
        {
            var pulse = O("shape", "sech2", "centerWavelengthM", Lam, "durationFwhmS", 50e-15, "peakPowerW", 6000.0);
            JsonObject Fiber(JsonObject area) { var el = O("id", "f", "type", "fiber", "lengthM", 0.3, "betasPsKm", new[] { -20.0, 0.12 }, "n2", 2.6e-20, "raman", "silica"); foreach (var kv in area) el.Set(kv.Key, kv.Value); return el; }
            var table = O("effectiveArea", O("wavelengthsNm", new[] { 1000.0, 1300.0, 1550.0, 1800.0, 2400.0 }, "modeFieldDiametersM", new[] { 4.0e-6, 5.0e-6, 6.0e-6, 7.2e-6, 9.0e-6 }));
            var r = Run(Fiber(table), pulse, 8192, 10e-12);
            double nIn = PhotonNumber(r.Input), nOut = PhotonNumber(r.Output);
            Assert.Close(nIn, nOut, 1e-6, 0, "photon number with A_eff(omega)");
            var rc = Run(Fiber(O("modeFieldDiameterM", 6.0e-6)), pulse, 8192, 10e-12);
            Assert.Greater(MaxDiff(rc.Output.Ax, r.Output.Ax), 1e-2, "the area table changes the output");
            Assert.Close(PhotonNumber(rc.Input), PhotonNumber(rc.Output), 1e-6, 0, "photon number with a constant area");
        }

        /// <summary>Without dispersion the intensity obeys dP/dz + 3 gamma tau P dP/dt = 0 (from N = i gamma (1 + i tau d/dt)(|A|^2 A)):
        /// the peak keeps P0 and arrives 3 gamma tau P0 z late, and the trailing edge steepens as the kinematic solution
        /// t = t0 + 3 gamma tau P0 f(t0) z, whose slope diverges at the shock distance z_s = sqrt(e/2) T0 / (3 gamma P0 tau) of a Gaussian
        /// (Anderson and Lisak, PRA 27, 1393 (1983); Agrawal, Nonlinear Fiber Optics, section 4.4: 0.39 L_NL / s). A user shock time
        /// of 3 fs (3.6 x 1/omega0) at 0.6 z_s.</summary>
        [Test(Reference = "Anderson & Lisak, PRA 27, 1393 (1983): Gaussian shock distance; kinematic self-steepening", Tolerance = "1 % (peak delay), 3 % (edge slope)")]
        public void UserShockTime_DelaysThePeak_AndSteepensTheEdge_AsTheKinematicSolution()
        {
            double tau = 3e-15, k = 3 * Gamma * tau * P0, zs = Math.Sqrt(Math.E / 2) * T0 / k, z = 0.6 * zs;
            var r = Run(Flat(z, "shockTimeS", tau), GaussP(), 8192, 8e-12);
            double delay = PeakTime(r.Output) - PeakTime(r.Input);
            Assert.Close(k * z, delay, 0.01, 0, "peak delay 3 gamma tau P0 z");
            // kinematic slope: dP/dt = P0 f'(t0) / (1 + k z f'(t0)), f = exp(-t0^2/T0^2), maximised over t0
            double best = 0;
            for (int i = 1; i < 200000; i++)
            {
                double t0 = i * 1e-5 * T0 * 3, f1 = -2 * t0 / (T0 * T0) * Math.Exp(-t0 * t0 / (T0 * T0));
                best = Math.Max(best, Math.Abs(P0 * f1 / (1 + k * z * f1)));
            }
            Assert.Close(best, MaxSlope(r.Output), 0.03, 0, "steepest edge at 0.6 z_s");
            Assert.Greater(MaxSlope(r.Output), 2 * MaxSlope(r.Input), "the edge has steepened");
        }

        /// <summary>A linear area A_eff(w) = A0 (1 + a (w - w0)) in the Laegsgaard form: to first order in the dispersion of the
        /// nonlinearity the rate is i gamma0 (1 + i(1/w0 - a/4) d/dt)(C C C*) with C = A - (a/4) i dA/dt, which gives
        /// dP/dz = -3 gamma0 (1/w0 - a/3) P dP/dt: the intensity steepens with tau_eff = 1/w0 - a/3, not with the 1/w0 - a of the
        /// gamma(w) = n2 w / (c A_eff(w)) form (Agrawal, section 2.3, which does not conserve the photon number; an independent
        /// split-step integration of that form gives 1/w0 - a to 0.3 %). a = -1 fs (area growing to the red): tau_eff = 1.156 fs, where
        /// 1/w0 - a would be 1.823 fs. The expansion drops the mixed a/w0 terms, which grow with the SPM chirp: at 0.1 of the shock
        /// distance the delay is within 0.5 % of 3 gamma0 tau_eff P0 z (and of a run with shockTimeS = tau_eff); at 0.5 it is 11 % short
        /// (the same in the engine and in an independent numpy integration of the Laegsgaard equation).</summary>
        [Test(Reference = "first-order expansion of the Laegsgaard (2007) form: tau_eff = 1/w0 - (dlnA_eff/dw)/3 (derived in docs/reference/fibers.md)", Tolerance = "1 %")]
        public void LinearAreaSlope_ShiftsTheSteepeningTime_ByOneThirdOfTheSlope()
        {
            double w0 = W(Lam), a = -1e-15, tauEff = 1 / w0 - a / 3, A0 = 50e-12;
            double l1 = 1250e-9, l2 = 2000e-9, w1 = W(l1), w2 = W(l2);
            var table = O("wavelengthsM", new[] { l1, l2 }, "areasM2", new[] { A0 * (1 + a * (w1 - w0)), A0 * (1 + a * (w2 - w0)) });   // linear in omega
            double kEff = 3 * Gamma * tauEff * P0, z = 0.1 * Math.Sqrt(Math.E / 2) * T0 / kEff;
            var r = Run(Flat(z, "effectiveArea", table), GaussP(), 8192, 8e-12);
            double delay = PeakTime(r.Output) - PeakTime(r.Input);
            Assert.Close(kEff * z, delay, 0.01, 0, "peak delay 3 gamma0 (1/w0 - a/3) P0 z");
            var rs = Run(Flat(z, "shockTimeS", tauEff), GaussP(), 8192, 8e-12);
            Assert.Close(PeakTime(rs.Output) - PeakTime(rs.Input), delay, 0.01, 0, "the same delay as shockTimeS = tau_eff");
        }

        /// <summary>The supercontinuum benchmark of Dudley, Genty and Coen (Rev. Mod. Phys. 78, 1135 (2006), Fig. 3) with its published
        /// shock time 0.56 fs (1/omega0 = 0.443 fs at 835 nm; the larger value holds the dispersion of the mode area): 50 fs, 10 kW sech
        /// pulse, 15 cm of PCF, beta2..beta10, gamma = 0.11 /(W m), Blow-Wood Raman. The soliton number is the published 8.7, the
        /// strongest blue feature is the dispersive wave at the phase-matching resonance the element reports (652 nm), and the shock
        /// time changes the output (the soliton self-frequency shift depends on it).</summary>
        [Test(Reference = "Dudley, Genty & Coen, Rev. Mod. Phys. 78, 1135 (2006), Fig. 3: N = 8.7, tau_shock = 0.56 fs; dispersive-wave phase matching", Tolerance = "1 % (N), 2 % (dispersive wave)")]
        public void DudleyBenchmark_WithItsPublishedShockTime_PutsTheDispersiveWaveAtTheResonance()
        {
            JsonObject Pcf(params object[] kv)
            {
                var el = O("id", "pcf", "type", "fiber", "lengthM", 0.15, "gamma", 0.11, "raman", "silica", "referenceWavelengthM", 835e-9,
                    "betasPsKm", new[] { -11.830, 8.1038e-2, -9.5205e-5, 2.0737e-7, -5.3943e-10, 1.3486e-12, -2.5495e-15, 3.0524e-18, -1.7140e-21 });
                foreach (var p in O(kv)) el.Set(p.Key, p.Value);
                return el;
            }
            var pulse = O("shape", "sech2", "centerWavelengthM", 835e-9, "durationFwhmS", 50e-15, "peakPowerW", 10e3);
            var r = Run(Pcf("shockTimeS", 0.56e-15), pulse, 8192, 12.5e-12, 1e-6);
            var v = r.Records[0].Values;
            Assert.Close(8.7, v["solitonNumber"], 0.01, 0, "soliton number");
            double res = v["dispersiveWaveWavelengthM"];
            Assert.Close(652e-9, res, 0.002, 0, "phase-matching resonance");
            // strongest spectral density (per wavelength) between 500 and 750 nm
            var w = r.Output.Grid.OmegaAbsolute; var S = r.Output.SpectralIntensity();
            double best = 0, lamBest = 0;
            for (int i = 0; i < w.Length; i++)
            {
                if (!(w[i] > 0)) continue;
                double lam = 2 * Math.PI * C / w[i];
                if (lam < 500e-9 || lam > 750e-9) continue;
                double sl = S[i] * w[i] * w[i];   // per wavelength
                if (sl > best) { best = sl; lamBest = lam; }
            }
            Assert.Close(res, lamBest, 0.02, 0, "blue spectral peak (dispersive wave)");
            var r0 = Run(Pcf(), pulse, 8192, 12.5e-12, 1e-6);
            Assert.Greater(MaxDiff(r0.Output.Ax, r.Output.Ax), 0.05, "0.56 fs against 1/omega0 changes the supercontinuum");
            // the shock-time-sensitive number: the Raman soliton (strongest density above 1000 nm) is 1145 nm with 0.56 fs, 1190 nm with 1/omega0
            double Red(PulseField p)
            {
                var ww = p.Grid.OmegaAbsolute; var ss = p.SpectralIntensity(); double bb = 0, lb = 0;
                for (int i = 0; i < ww.Length; i++) { if (!(ww[i] > 0)) continue; double lam = 2 * Math.PI * C / ww[i]; if (lam < 1000e-9 || lam > 1400e-9) continue; double sl = ss[i] * ww[i] * ww[i]; if (sl > bb) { bb = sl; lb = lam; } }
                return lb;
            }
            double red = Red(r.Output), red0 = Red(r0.Output);
            Assert.Close(1145e-9, red, 0.01, 0, "Raman soliton with tau_shock = 0.56 fs (this engine; not read off the published figure)");
            Assert.Greater(red0 - red, 25e-9, "a larger shock time slows the soliton self-frequency shift here");
        }

        /// <summary>The area table reaches the device as its Laegsgaard weights; the shock time reaches the device
        /// as OmegaCenter = 1/tau of its factor 1 + OmegaOffset / OmegaCenter.</summary>
        [Test(Reference = "device spec contract (plugins/gpu: factor 1 + OmegaOffset / OmegaCenter)")]
        public void DeviceSpec_CarriesTheAreaWeights_AndTheShockTime()
        {
            var g = FrequencyGrid.Create(256, 2e-15, W(Lam));
            var ph = new double[256]; var amp = Enumerable.Repeat(1.0, 256).ToArray();
            var beam = new ConstantBeam { Wx = 1e-5, Wy = 1e-5, Area = 1e-10 };
            var m = new NonlinearMedium { N2 = 2.6e-20, AreaRatio = w => 1 + 1e-16 * (w - W(Lam)) };
            var p = new EnvelopeProblem(g, m, beam, 1, ph, amp, null, null, true, 0, 0, "f");
            var weights = p.DeviceSpec()?.AreaWeight;
            Assert.True(weights != null && p.DeviceUnsupportedReason == null, "the weights are in the device form: " + p.DeviceUnsupportedReason);
            Assert.Close(Math.Pow(1 + 1e-16 * g.OmegaOffset[0], -0.25), weights[0], 1e-12, 0, "r^(-1/4) at the lowest bin");
            var m2 = new NonlinearMedium { N2 = 2.6e-20, ShockTimeS = 0.56e-15 };
            var s = new EnvelopeProblem(g, m2, beam, 1, ph, amp, null, null, true, 0, 0, "f").DeviceSpec();
            Assert.Close(1 / 0.56e-15, s.OmegaCenter, 1e-15, 0, "OmegaCenter = 1/tau");
        }

        /// <summary>An effectiveArea table with effectiveAreaM2 is ambiguous and rejected; a non-positive area is rejected.</summary>
        [Test(Reference = "input validation")]
        public void AreaTable_Errors_SayWhatIsWrong()
        {
            var pulse = GaussP();
            string Msg(Action a) { try { a(); } catch (Exception ex) { return ex.Message; } return "nothing thrown"; }
            var m1 = Msg(() => Run(Flat(0.1, "effectiveAreaM2", 50e-12, "effectiveArea", O("wavelengthsM", new[] { 1e-6, 2e-6 }, "areasM2", new[] { 1e-11, 2e-11 })), pulse, 1024, 4e-12));
            Assert.True(m1.Contains("not both"), m1);
            var m2 = Msg(() => Run(Flat(0.1, "effectiveArea", O("wavelengthsM", new[] { 1e-6, 2e-6 }, "areasM2", new[] { 1e-11, -2e-11 })), pulse, 1024, 4e-12));
            Assert.True(m2.Contains("positive"), m2);
        }

        /// <summary>Derivation of the Gaussian shock distance used above: along the characteristics t = t0 + k f(t0) z (k = 3 gamma tau P0, f = exp(-t0^2/T0^2))
        /// the slope is P0 f'(t0) / (1 + k z f'(t0)), which diverges first where f' is most negative, f'(t0) = -sqrt(2/e) / T0 at t0 = T0 / sqrt 2, i.e. at
        /// z_s = sqrt(e/2) T0 / k. The test checks the formula numerically (the first z at which min over t0 of 1 + k z f' reaches zero), then runs the
        /// dispersionless fibre up to 1.0 and 1.5 z_s: the trailing-edge slope grows monotonically (0.6 z_s, 1.0 z_s, 1.5 z_s: 2.5, 50 and 280 times the input slope), at z_s it is many times
        /// that at 0.6 z_s (the continuum slope is infinite there; the grid regularises it), the peak keeps P0 within 2 % up to z_s (measured 1.0010) and nothing is NaN.
        /// Past z_s the front is a numerical shock (the engine has no shock-capturing term): the peak rings up to 1.30 P0 and stays below 1.5 P0; only
        /// these robust signatures are asserted, not a slope.</summary>
        [Test(Reference = "Anderson & Lisak, PRA 27, 1393 (1983): Gaussian shock distance z_s = sqrt(e/2) T0 / (3 gamma P0 tau); method of characteristics for dP/dz + 3 gamma tau P dP/dt = 0", Tolerance = "1e-4 (z_s formula against the numerical minimum); steepening and finite-field signatures at 1.0 and 1.5 z_s")]
        public void UserShockTime_UpToAndPastTheShockDistance()
        {
            double tau = 3e-15, k = 3 * Gamma * tau * P0, zs = Math.Sqrt(Math.E / 2) * T0 / k;
            double fmin = 0;
            for (int i = 1; i < 400000; i++) { double x = i * 1e-5, f1 = -2 * x / T0 * Math.Exp(-x * x); fmin = Math.Min(fmin, f1 * T0); }
            Assert.Close(zs, T0 / (k * -fmin), 1e-4, 0, "z_s from the numerical minimum of f'");
            var slopes = new double[3]; var fr = new[] { 0.6, 1.0, 1.5 };
            for (int j = 0; j < 3; j++)
            {
                var r = Run(Flat(fr[j] * zs, "shockTimeS", tau), GaussP(), 16384, 8e-12);
                var a = r.Output.TemporalAx(); double pk = 0;
                foreach (var c in a) { Assert.True(!double.IsNaN(c.Real) && !double.IsNaN(c.Imaginary), "NaN at " + fr[j] + " z_s"); pk = Math.Max(pk, c.Real * c.Real + c.Imaginary * c.Imaginary); }
                slopes[j] = MaxSlope(r.Output);
                Console.WriteLine($"    {fr[j]} z_s: max slope {slopes[j] / MaxSlope(r.Input):F2} x input, peak {pk / P0:F4} P0");
                if (j < 2) Assert.Close(P0, pk, 0.02, 0, "peak power at " + fr[j] + " z_s"); else Assert.Less(pk, 1.5 * P0, "beyond z_s the numerical shock overshoots (measured 1.30 P0) but stays bounded");
            }
            Assert.Greater(slopes[1], 3 * slopes[0], "the edge at z_s is much steeper than at 0.6 z_s");
            Assert.Greater(slopes[2], slopes[1], "and steeper still beyond it");
        }

        /// <summary>The carrier-resolved field model (fieldMode "carrier", the real field E(t) with the instantaneous chi(3) polarisation) of a
        /// dispersionless, Raman-free fibre shocks at the same distance as the envelope model with the default shock time 1/omega0: a 10 fs
        /// Gaussian at 1030 nm in a flat Kerr medium (n2 = 2.5e-20 m^2/W, no dispersion), run to 0.3, 0.6 and 1.0 z_s (z_s = sqrt(e/2) T0 / (3 gamma P0 / omega0), set to 1 mm by the peak power). The two models
        /// steepen the same way. The envelope model's centroid delay equals the kinematic value
        /// k z / (2 sqrt 2) of dP/dz = -(3 gamma tau / 2) d(P^2)/dt (d<t P>/dz = (3 gamma tau / 2) int P^2 dt, int P^2 / int P = P0 / sqrt 2 for a Gaussian) to 2 %
        /// (measured 1e-4). Without dispersion the third harmonic is phase matched, which the carrier model includes: its fundamental is delayed by
        /// 0.75 of the envelope value, so only a bracket is asserted for the delay.</summary>
        [Test(Reference = "Anderson & Lisak, PRA 27, 1393 (1983): shock distance of the first-order envelope equation; carrier-resolved model agrees to the order of 1 / (omega0 T0)", Tolerance = "2 % (envelope centroid delay); carrier model: bracket 0.5-1.02 of the envelope delay and steepening only (phase-matched third harmonic)")]
        public void CarrierResolvedField_ShocksAtTheEnvelopeShockDistance()
        {
            double lam = 1030e-9, w0 = 2 * Math.PI * C / lam, t0 = 10e-15, n2 = 2.5e-20, area = 1e-8, gam = n2 * w0 / (C * area);
            double zs = 1e-3, k = Math.Sqrt(Math.E / 2) * t0 / zs, p0 = k * w0 / (3 * gam);   // k = 3 gamma tau P0 with tau = 1/omega0, so that z_s = 1 mm
            var pulse = O("shape", "gaussian", "centerWavelengthM", lam, "durationFwhmS", 2 * Math.Sqrt(Math.Log(2)) * t0, "peakPowerW", p0);
            foreach (double f in new[] { 0.3, 0.6, 1.0 })
            {
                RunResult Go2(string mode)
                    => Go(PropagationTests.FlatKerrSystem(f * zs), Spec(pulse, O("grid", O("auto", false, "n", 16384, "windowS", 1e-12), "physics", O("selfSteepening", true, "fieldMode", mode, "raman", false), "stepper", O("tolerance", 1e-8))));
                var env = Go2("envelope"); var car = Go2("carrier");
                // the carrier model's output also holds the third harmonic (offset 2 omega0); the fundamental's envelope is compared
                PulseField Fund(PulseField q) { var x = (Complex[])q.Ax.Clone(); for (int i = 0; i < x.Length; i++) if (Math.Abs(q.Grid.OmegaOffset[i]) > w0) x[i] = Complex.Zero; return q.WithSpectrum(x, new Complex[x.Length]); }
                double Centroid(PulseField q) { var a = q.TemporalAx(); var t = q.Grid.Time; double m0 = 0, m1 = 0; for (int i = 0; i < a.Length; i++) { double pw = a[i].Real * a[i].Real + a[i].Imaginary * a[i].Imaginary; m0 += pw; m1 += pw * t[i]; } return m1 / m0; }
                double dE = Centroid(Fund(env.Output)) - Centroid(Fund(env.Input)), dC = Centroid(Fund(car.Output)) - Centroid(Fund(car.Input)), dA = k * f * zs / (2 * Math.Sqrt(2));
                double sE = MaxSlope(Fund(env.Output)), sC = MaxSlope(Fund(car.Output));
                Console.WriteLine($"    {f} z_s: centroid delay envelope {dE * 1e15:F3} fs, carrier {dC * 1e15:F3} fs (analytic k z / 2 sqrt 2 = {dA * 1e15:F3}); steepest edge carrier / envelope {sC / sE:F3}");
                if (f >= 1.0)
                {
                    // at z_s the front is a numerical shock in both models (the centroid is then 4 % below the kinematic value): edge only
                    Assert.Greater(sC, 2 * MaxSlope(Fund(car.Input)), "carrier-resolved front has steepened at z_s (3.1 x measured: the phase-matched third harmonic takes the sharpest part of the front)");
                    Assert.Greater(sE, 2 * MaxSlope(Fund(env.Input)), "envelope front has steepened at z_s (4.3 x measured after the low-pass to the fundamental)");
                    continue;
                }
                Assert.Close(dA, dE, 0.02, 0, "envelope centroid delay against the kinematic value");
                // dispersionless: the third harmonic is phase matched and takes part of the nonlinear drive, so the carrier model's fundamental is
                // delayed by less than the envelope model's (0.75 of it at 0.6 z_s): only the sign and the bracket are asserted, not an equality
                Assert.Greater(dC, 0.5 * dE, "carrier model delays the centroid, same sign"); Assert.Less(dC, 1.02 * dE, "and by no more than the envelope model");
                Assert.Greater(sC, MaxSlope(Fund(car.Input)), "carrier-resolved edge has steepened at " + f + " z_s");
            }
        }

        /// <summary>In a dispersive medium with a phase-mismatched third harmonic the carrier-resolved fundamental follows the envelope model: the
        /// harmonic is no longer phase matched, so it stops taking part of the nonlinear drive. Over 0.3 z_s the shortfall of the carrier-resolved
        /// centroid delay against the envelope model's, 1 - delay_carrier / delay_envelope, is 0.50, 0.50, 0.48 gamma P0 / dk over dk = 1.3e5 to 2.7e6 / m
        /// (gamma P0 = 7.1e3 / m). The leading-order law is derived and gated in
        /// <see cref="CarrierResolvedShockDelay_MismatchedThirdHarmonic_FollowsTheCascadedShockLaw"/>: 1 - ratio = (2/3) sqrt(2/3) gamma P0 / dk = 0.544 gamma P0 / dk
        /// for the input pulse. Over 0.3 z_s the pulse has been reshaped by dispersion and SPM, which lowers int P^3 / int P^2 and so the coefficient
        /// (0.50 here, lower at the largest dk where the dispersion length is shortest). This test stays as a regression of that measured value.
        /// The flat (dk = 0) 0.75 is a shock effect (see the characteristics test). Both models carry the same group-velocity dispersion b2.</summary>
        [Test(Reference = "limit: a phase-mismatched third harmonic (quadratic-phase medium, dk = 2 b2 w0^2) leaves the envelope model's shock delay; over 0.3 z_s the shortfall is 0.50 gamma P0 / dk (measured regression, below the derived leading-order 0.544 by the reshaping of the pulse)", Tolerance = "delay ratio 1 - c gamma P0 / dk with c = 0.50 +- 10 %, at three mismatches a factor 5 and 4 apart")]
        public void CarrierResolvedShockDelay_ApproachesTheEnvelopeWithAMismatchedThirdHarmonic()
        {
            double lam = 1030e-9, w0 = 2 * Math.PI * C / lam, t0 = 10e-15, n2 = 2.5e-20, area = 1e-8, gam = n2 * w0 / (C * area);
            double zs = 1e-3, k = Math.Sqrt(Math.E / 2) * t0 / zs, p0 = k * w0 / (3 * gam), f = 0.3;
            var pulse = O("shape", "gaussian", "centerWavelengthM", lam, "durationFwhmS", 2 * Math.Sqrt(Math.Log(2)) * t0, "peakPowerW", p0);
            PulseField Fund(PulseField q) { var x = (Complex[])q.Ax.Clone(); for (int i = 0; i < x.Length; i++) if (Math.Abs(q.Grid.OmegaOffset[i]) > w0) x[i] = Complex.Zero; return q.WithSpectrum(x, new Complex[x.Length]); }
            double Centroid(PulseField q) { var a = q.TemporalAx(); var t = q.Grid.Time; double m0 = 0, m1 = 0; for (int i = 0; i < a.Length; i++) { double pw = a[i].Real * a[i].Real + a[i].Imaginary * a[i].Imaginary; m0 += pw; m1 += pw * t[i]; } return m1 / m0; }
            foreach (double b2 in new[] { 2e-26, 1e-25, 4e-25 })
            {
                RunResult Go2(string mode) => Go(PropagationTests.FlatKerrSystem(f * zs, n2, PropagationTests.Beta2Material(b2, n2), "custom"), Spec(pulse, O("grid", O("auto", false, "n", 16384, "windowS", 1e-12), "physics", O("selfSteepening", true, "fieldMode", mode, "raman", false), "stepper", O("tolerance", 1e-8))));
                var env = Go2("envelope"); var car = Go2("carrier");
                double dE = Centroid(Fund(env.Output)) - Centroid(Fund(env.Input)), dC = Centroid(Fund(car.Output)) - Centroid(Fund(car.Input)), dk = 2 * b2 * w0 * w0;
                double c = (1 - dC / dE) * dk / (gam * p0);
                Console.WriteLine($"    dk = {dk:G3} /m: envelope {dE * 1e15:F4} fs, carrier {dC * 1e15:F4} fs, ratio {dC / dE:F4}, coefficient {c:F3}");
                Assert.Close(0.5, c, 0.10, 0, "shortfall coefficient (1 - ratio) dk / (gamma P0) at dk = " + dk.ToString("G3"));
            }
        }

        /// <summary>The cascaded third-harmonic correction to the carrier-resolved shock delay, derived to first order in gamma P0 / dk.
        /// Real field E = Re[A e^{i w0 t} + B e^{3 i w0 t}] (sqrt(W)), E_z = -alpha d(E^3)/dt with alpha = 4 gamma / (3 w0) (characteristics test below).
        /// The fundamental part of E^3 is (1/4)(3 |A|^2 A + 3 A*^2 B + ...), the third-harmonic part (1/4) A^3, so in the frame of the fundamental
        ///   A_z = -(gamma / w0)(i w0 + d_t)[|A|^2 A + A*^2 B],   B_z = -i dk B - delta B_t - i gamma (1 + d_t / (3 i w0)) A^3,
        /// with dk = k(3 w0) - 3 k(w0) = 2 b2 w0^2 and the walk-off delta = k'(3 w0) - k'(w0) = 2 b2 w0 of the quadratic-phase medium (delta / dk = 1 / w0).
        /// For dk z >> 1 the bound harmonic is B = -(gamma / dk)[A^3 - (2/3) d_t(A^3) / (i w0)] (its own shock factor 1/3 and the walk-off -1 together),
        /// and the time-derivative terms of A_z for a real envelope become -(gamma / w0) d_t(A^3) + (3/5)(gamma^2 / (w0 dk)) d_t(A^5).
        /// A term -c d_t(A^m) moves the power centroid at the rate (2 c m / (m + 1)) int A^(m+1) dt / int A^2 dt, so
        ///   delay_carrier / delay_envelope = 1 - (2/3)(gamma / dk) int P^3 dt / int P^2 dt = 1 - (2/3) sqrt(2/3) gamma P0 / dk   (Gaussian power P0 e^{-t^2/t0^2}).
        /// The free harmonic born at z = 0 beats with the bound one (relative size about 1 / (dk z)) and walks off; the gate uses dk z >= 50 and z
        /// at 0.08 to 0.2 of the dispersion length t0^2 / b2, where the measured coefficient is 0.542, 0.545, 0.543, 0.547 (0.554 and 0.559 at dk z = 27 and 33).
        /// The earlier first-order estimate "near 1" left out the walk-off of the bound harmonic and the power weighting.</summary>
        [Test(Reference = "first-order cascaded-THG shock law 1 - delay_carrier / delay_envelope = (2/3) sqrt(2/3) gamma P0 / dk (derived in the summary from E_z = -alpha d(E^3)/dt, alpha = 4 gamma / 3 w0, quadratic-phase medium)", Tolerance = "2 % of the coefficient 0.5443 (free-harmonic beat about 1 / (dk z) at dk z >= 50; measured within 0.6 %)")]
        public void CarrierResolvedShockDelay_MismatchedThirdHarmonic_FollowsTheCascadedShockLaw()
        {
            double lam = 1030e-9, w0 = 2 * Math.PI * C / lam, t0 = 10e-15, n2 = 2.5e-20, area = 1e-8, gam = n2 * w0 / (C * area);
            double zs = 1e-3, k = Math.Sqrt(Math.E / 2) * t0 / zs, p0 = k * w0 / (3 * gam), expected = 2.0 / 3 * Math.Sqrt(2.0 / 3);
            var pulse = O("shape", "gaussian", "centerWavelengthM", lam, "durationFwhmS", 2 * Math.Sqrt(Math.Log(2)) * t0, "peakPowerW", p0);
            PulseField Fund(PulseField q) { var x = (Complex[])q.Ax.Clone(); for (int i = 0; i < x.Length; i++) if (Math.Abs(q.Grid.OmegaOffset[i]) > w0) x[i] = Complex.Zero; return q.WithSpectrum(x, new Complex[x.Length]); }
            double Centroid(PulseField q) { var a = q.TemporalAx(); var t = q.Grid.Time; double m0 = 0, m1 = 0; for (int i = 0; i < a.Length; i++) { double pw = a[i].Real * a[i].Real + a[i].Imaginary * a[i].Imaginary; m0 += pw; m1 += pw * t[i]; } return m1 / m0; }
            foreach (var (f, b2) in new[] { (0.02, 4e-25), (0.01, 1e-24), (0.015, 1e-24), (0.01, 2e-24) })
            {
                RunResult Go2(string mode) => Go(PropagationTests.FlatKerrSystem(f * zs, n2, PropagationTests.Beta2Material(b2, n2), "custom"), Spec(pulse, O("grid", O("auto", false, "n", 16384, "windowS", 1e-12), "physics", O("selfSteepening", true, "fieldMode", mode, "raman", false), "stepper", O("tolerance", 1e-8))));
                var env = Go2("envelope"); var car = Go2("carrier");
                double dE = Centroid(Fund(env.Output)) - Centroid(Fund(env.Input)), dC = Centroid(Fund(car.Output)) - Centroid(Fund(car.Input)), dk = 2 * b2 * w0 * w0;
                double c = (1 - dC / dE) * dk / (gam * p0);
                Console.WriteLine($"    dk = {dk:G3} /m, dk z = {dk * f * zs:F0}, z / L_D = {f * zs * b2 / (t0 * t0):F3}: ratio {dC / dE:F5}, coefficient {c:F4} (derived {expected:F4})");
                Assert.Close(expected, c, 0.02, 0, "cascaded shock coefficient at dk = " + dk.ToString("G3") + ", z = " + (f * zs).ToString("G3"));
            }
        }

        /// <summary>The carrier-resolved shock delay of the fundamental, derived exactly. A dispersionless, Raman-free Kerr medium propagates the real
        /// field E(z, t) (in sqrt(W): E = Re[A exp(i w0 t)], A the envelope, A^2 the power) by the unidirectional wave equation with the instantaneous
        /// polarisation, E_z = -alpha d(E^3)/dt. Matching its first-order fundamental, -(3 alpha / 4) d(A^3)/dt, to the envelope model's
        /// -gamma tau d(A^3)/dt (tau = 1/w0) gives alpha = 4 gamma / (3 w0). This is the inviscid Burgers equation E_z + 3 alpha E^2 E_t = 0, solved by its
        /// characteristics until the shock: E(z, t0 + 3 alpha z E0(t0)^2) = E0(t0). The test applies that map to the input field (a cosine carrier under
        /// a Gaussian envelope), keeps the fundamental (analytic signal, angular frequency 0 to 2 w0, as the engine's own comparison does) and compares the
        /// centroid of its power with the carrier-resolved model's (measured agreement 1e-4; the map is single valued up to the carrier shock at
        /// z_b = 1 / (6 alpha w0 A^2 / 2) = 1 / (4 gamma P0) = 0.035 z_s of the flat-medium test above, so the delay of 0.75 of the envelope's measured at 0.3 to 0.6 z_s there is a
        /// post-shock number of the grid-regularised carrier front and has no closed form; the envelope delay is k z / (2 sqrt 2) and the carrier's is 0.999, 0.997, 0.987, 0.970 of it
        /// at 0.005, 0.01, 0.02, 0.03 z_s).</summary>
        [Test(Reference = "exact characteristics solution E(z, t0 + 3 alpha z E0^2) = E0 of the dispersionless, instantaneous-Kerr carrier-resolved model (alpha = 4 gamma / 3 w0 from the envelope limit), fundamental by analytic-signal filtering", Tolerance = "carrier-resolved centroid delay within 2e-3 of the characteristics solution at 0.005 to 0.03 z_s (before the carrier shock at 0.035 z_s)")]
        public void CarrierResolvedShockDelay_FollowsTheCharacteristicsSolution()
        {
            double lam = 1030e-9, w0 = 2 * Math.PI * C / lam, t0 = 10e-15, n2 = 2.5e-20, area = 1e-8, gam = n2 * w0 / (C * area);
            double zs = 1e-3, k = Math.Sqrt(Math.E / 2) * t0 / zs, p0 = k * w0 / (3 * gam), alpha = 4 * gam / (3 * w0);
            var pulse = O("shape", "gaussian", "centerWavelengthM", lam, "durationFwhmS", 2 * Math.Sqrt(Math.Log(2)) * t0, "peakPowerW", p0);
            const int N = 65536; const double Win = 1e-12; double dt = Win / N;
            double Ref(double z)
            {
                // E(t) on the uniform grid from the map t = t0' + 3 alpha z E0(t0')^2 (monotone before the shock)
                var tx = new double[N]; var ev = new double[N];
                for (int i = 0; i < N; i++) { double a = (i - N / 2) * dt; double e0 = Math.Sqrt(p0) * Math.Exp(-a * a / (2 * t0 * t0)) * Math.Cos(w0 * a); tx[i] = a + 3 * alpha * z * e0 * e0; ev[i] = e0; }
                var e = new Complex[N]; int j = 0;
                for (int i = 0; i < N; i++)
                {
                    double t = (i - N / 2) * dt;
                    while (j < N - 2 && tx[j + 1] < t) j++;
                    double u = (t - tx[j]) / (tx[j + 1] - tx[j]); e[i] = ev[j] + Math.Max(0, Math.Min(1, u)) * (ev[j + 1] - ev[j]);
                }
                var sp = UltrafastEngine.Numerics.ComplexFft.Forward(e);
                for (int i = 0; i < N; i++) { double w = 2 * Math.PI * (i < N / 2 ? i : i - N) / Win; if (w <= 0 || w > 2 * w0) sp[i] = Complex.Zero; }
                var an = UltrafastEngine.Numerics.ComplexFft.Inverse(sp); double m0 = 0, m1 = 0;
                for (int i = 0; i < N; i++) { double pw = an[i].Real * an[i].Real + an[i].Imaginary * an[i].Imaginary; m0 += pw; m1 += pw * (i - N / 2) * dt; }
                return m1 / m0;
            }
            double c0 = Ref(0);
                        foreach (double f in new[] { 0.005, 0.01, 0.02, 0.03 })   // z_b = 1 / (4 gamma P0) = 0.035 z_s: the map is single valued before it
            {
                var car = Go(PropagationTests.FlatKerrSystem(f * zs), Spec(pulse, O("grid", O("auto", false, "n", 16384, "windowS", Win), "physics", O("selfSteepening", true, "fieldMode", "carrier", "raman", false), "stepper", O("tolerance", 1e-8))));
                PulseField Fund(PulseField q) { var x = (Complex[])q.Ax.Clone(); for (int i = 0; i < x.Length; i++) if (Math.Abs(q.Grid.OmegaOffset[i]) > w0) x[i] = Complex.Zero; return q.WithSpectrum(x, new Complex[x.Length]); }
                double Centroid(PulseField q) { var a = q.TemporalAx(); var t = q.Grid.Time; double m0 = 0, m1 = 0; for (int i = 0; i < a.Length; i++) { double pw = a[i].Real * a[i].Real + a[i].Imaginary * a[i].Imaginary; m0 += pw; m1 += pw * t[i]; } return m1 / m0; }
                double dC = Centroid(Fund(car.Output)) - Centroid(Fund(car.Input)), dR = Ref(f * zs) - c0, dEnv = k * f * zs / (2 * Math.Sqrt(2));
                Console.WriteLine($"    {f} z_s: carrier centroid delay {dC * 1e15:F4} fs, characteristics {dR * 1e15:F4} fs, envelope model {dEnv * 1e15:F4} fs (carrier / envelope {dC / dEnv:F3}, characteristics / envelope {dR / dEnv:F3})");
                Assert.Close(dR, dC, 2e-3, 0, "carrier-resolved centroid delay against the characteristics solution at " + f + " z_s");
            }
        }
    }
}
