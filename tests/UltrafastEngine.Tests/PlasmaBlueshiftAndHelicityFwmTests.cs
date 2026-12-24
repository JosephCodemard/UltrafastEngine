// PlasmaBlueshiftAndHelicityFwmTests: dispersion-only analogues of two Luna.jl examples: the photoionisation-induced blueshift in a gas cell (plasma refraction only; L6)
// and four-wave mixing with circular pulses of the same and of opposite helicity in a dispersionless Kerr medium (L7).
// Classes: PlasmaBlueshiftAndHelicityFwmTests.
using System;
using System.Linq;
using UltrafastEngine.Physics;
using UltrafastEngine.Pulses;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Photo-ionisation and plasma")]
    public class PlasmaBlueshiftAndHelicityFwmTests
    {
        private const double Area = 1e-7, Lam = 800e-9;

        private static RunResult Cell(double energyJ, double len, double pressureBar)
        {
            var o = O("format", "ultrafast-system", "version", 2, "name", "cell", "materials", O("gas", O("gas", O("species", "Ar", "pressureBar", pressureBar), "n2", 0.0)));
            var ion = O("model", "adk", "avalanche", false, "recombinationTimeS", 1e30, "collisionTimeS", 1e-3, "skipNegligible", false, "absorption", false);
            o.Set("elements", A(O("id", "cell", "type", "bulk", "material", "gas", "lengthM", len, "beam", O("kind", "constant", "areaM2", Area), "ionization", ion)));
            var run = O("format", "ultrafast-run", "version", 2, "physics", O("selfSteepening", false), "stepper", O("tolerance", 1e-10));
            run.Set("pulse", O("shape", "gaussian", "centerWavelengthM", Lam, "durationFwhmS", 30e-15, "energyJ", energyJ));
            return Simulation.Run(SystemDescription.FromJson(o), Specs.RunSpec.FromJson(run));
        }

        [Test(Reference = "Plasma-only blueshift (Wood, Joshi & Meyerhofer / Saleh et al., Phys. Rev. Lett. 107, 203902 (2011) for the fibre case): a thin plasma of density rho(t) << rho_c gives the phase phi = -omega0 z rho(t) / (2 c rho_c) and the intensity-weighted frequency shift delta omega = (omega0 z / (2 c rho_c)) <d rho / dt>_I; so the shift is proportional to z and to the gas density",
            Tolerance = "5 % against the quadrature of the engine's own ADK rate on the input pulse; ratios of 2 (length, pressure) within 5 %")]
        public void PlasmaOnly_Blueshift_FollowsTheIonisationRise()
        {
            double w0 = W(Lam), rhoC = 8.8541878128e-12 * 9.1093837015e-31 * w0 * w0 / (1.602176634e-19 * 1.602176634e-19), c = 299792458.0;
            var adk = new AdkRate(15.76, 1, 1);
            double Shift(double energyJ, double len, double bar, out double frac)
            {
                var r = Cell(energyJ, len, bar);
                double rho0 = r.Records[0].Values["peakElectronDensityM3"] / r.Records[0].Values["peakIonizationFraction"];
                // the engine's own rate on the input pulse: the electron density rho(t) = rho0 (1 - exp(-integral W dt)), the intensity-weighted d rho / dt
                var ax = r.Input.TemporalAx(); var t = r.Input.Grid.Time; int n = ax.Length;
                var rho = new double[n]; double cum = 0, wPrev = 0;
                for (int k = 0; k < n; k++)
                {
                    double w = adk.Rate(ax[k].Real * ax[k].Real / Area + ax[k].Imaginary * ax[k].Imaginary / Area);
                    if (k > 0) cum += 0.5 * (w + wPrev) * (t[k] - t[k - 1]);
                    wPrev = w; rho[k] = rho0 * (1 - Math.Exp(-cum));
                }
                double num = 0, den = 0;
                for (int k = 1; k < n - 1; k++) { double p = ax[k].Real * ax[k].Real + ax[k].Imaginary * ax[k].Imaginary; num += p * (rho[k + 1] - rho[k - 1]) / (t[k + 1] - t[k - 1]); den += p; }
                frac = rho[n - 1] / rho0;
                double analytic = w0 * len / (2 * c * rhoC) * num / den;
                double measured = SpectralCentroid(r.Output) - SpectralCentroid(r.Input);
                Console.WriteLine($"    E = {energyJ * 1e3} mJ, z = {len * 1e3} mm, {bar} bar: ionised {frac:E3}, measured shift {measured:E4} rad/s, analytic {analytic:E4} (ratio {measured / analytic:F4})");
                Assert.Greater(measured, 0, "a blueshift");
                Assert.Close(analytic, measured, 0.05, 0, "centroid shift against the plasma-refraction law");
                return measured;
            }
            double f1, f2, f3;
            double a = Shift(2.0e-3, 1e-3, 1.0, out f1), b = Shift(2.0e-3, 2e-3, 1.0, out f2), d = Shift(2.0e-3, 1e-3, 2.0, out f3);
            Assert.True(f1 > 1e-5 && f1 < 5e-2, "thin plasma: ionised fraction " + f1);
            double hi = Shift(3.0e-3, 1e-3, 1.0, out double f4);
            Assert.True(f4 > 1e-3 && f4 < 0.2 && hi > 10 * a, "a higher energy: ionised fraction " + f4 + ", shift " + hi / a + " times the first");
            Assert.Close(2.0, b / a, 0.05, 0, "shift doubles with the length");
            Assert.Close(2.0, d / a, 0.05, 0, "shift doubles with the density");
        }

        // ---- L7: four-wave mixing of two circular tones in a dispersionless Kerr fibre ----
        private const double L1 = 800e-9, N1Waves = 10.25;   // tone 1 and the plate order at 800 nm; tone 2 sits at 800 nm / (1 + 0.5 / 10.25), where the same plate has 10.75 waves
        private static readonly double L2 = L1 / (1 + 0.5 / N1Waves);

        private static JsonObject TwoTones(double widthM)
        {
            var wl = new System.Collections.Generic.List<double>(); var iv = new System.Collections.Generic.List<double>();
            double lo = 740e-9, hi = 830e-9, dl = 0.05e-9; double s = widthM / 2.3548;
            for (double l = lo; l <= hi; l += dl) { wl.Add(l); iv.Add(Math.Exp(-0.5 * Math.Pow((l - L1) / s, 2)) + 2 * Math.Exp(-0.5 * Math.Pow((l - L2) / s, 2))); }
            var sp = O("wavelengthsM", wl.ToArray(), "intensity", iv.ToArray());
            return O("shape", "spectrum", "spectrum", sp, "energyJ", 1e-9);
        }

        private static RunResult TwoToneRun(string input, bool plate, double peakFraction, double fibreM, double gamma, double power)
        {
            var o = O("format", "ultrafast-system", "version", 2, "name", "fwm");
            var els = new System.Collections.Generic.List<JsonValue>();
            if (plate) els.Add(O("id", "wp", "type", "waveplate", "retardanceWaves", N1Waves, "axisDeg", 0.0, "designWavelengthM", L1));
            if (fibreM > 0) els.Add(O("id", "f", "type", "fiber", "lengthM", fibreM, "betasSkPerM", new[] { 0.0 }, "gamma", gamma, "raman", "none", "selfSteepening", false, "referenceWavelengthM", L1));
            else els.Add(O("id", "gap", "type", "gap", "lengthM", 0.0, "material", "Vacuum"));
            o.Set("elements", new JsonArray(els.ToArray()));
            var pulse = TwoTones(1.0e-9); pulse.Set("polarization", input); pulse.Remove("energyJ"); pulse.Set("peakPowerW", power);
            return Go(SystemDescription.FromJson(o), Spec(pulse, O("physics", O("polarization", "jones"), "grid", O("auto", false, "n", 8192, "windowS", 6e-12), "stepper", O("tolerance", 1e-9))));
        }

        private static (double s0, double s3) Band(PulseField p, double lambdaM, double halfWidthHz)
        {
            var w = p.Grid.OmegaAbsolute; double w0 = W(lambdaM), hw = 2 * Math.PI * halfWidthHz, s0 = 0, s3 = 0;
            for (int i = 0; i < w.Length; i++)
            {
                if (Math.Abs(w[i] - w0) > hw) continue;
                var x = p.Ax[i]; var y = p.Ay[i];
                s0 += x.Real * x.Real + x.Imaginary * x.Imaginary + y.Real * y.Real + y.Imaginary * y.Imaginary;
                s3 += 2 * (x.Real * y.Imaginary - x.Imaginary * y.Real);
            }
            return (s0, s3);
        }

        /// <summary>The tone at wavelength lambdaM (a band of +- halfWidthHz) of a field as a complex envelope in the frame rotating with the tone, in sqrt(W) per circular unit
        /// (for a circular field |a|^2 = |Ax|^2 + |Ay|^2 and a = sqrt(2) Ax up to a constant phase).</summary>
        private static System.Numerics.Complex[] ToneEnvelope(PulseField p, double lambdaM, double halfWidthHz)
        {
            var w = p.Grid.OmegaAbsolute; double w0 = W(lambdaM), hw = 2 * Math.PI * halfWidthHz; int n = w.Length;
            var ax = new System.Numerics.Complex[n]; var ay = new System.Numerics.Complex[n];
            for (int i = 0; i < n; i++) if (Math.Abs(w[i] - w0) <= hw) { ax[i] = p.Ax[i]; ay[i] = p.Ay[i]; }
            var f = p.WithSpectrum(ax, ay); var t = f.TemporalAx(); var tt = p.Grid.Time; var a = new System.Numerics.Complex[n];
            double carrier = w[n / 2] - p.Grid.OmegaOffset[n / 2];
            for (int i = 0; i < n; i++) a[i] = System.Numerics.Complex.Sqrt(2) * t[i] * System.Numerics.Complex.Exp(new System.Numerics.Complex(0, (w0 - carrier) * tt[i]));
            return a;
        }

        private static double ToneEnergy(PulseField p, double lambdaM, double halfWidthHz)
        {
            var a = ToneEnvelope(p, lambdaM, halfWidthHz); var tt = p.Grid.Time; double dt = tt[1] - tt[0], e = 0;
            foreach (var c in a) e += (c.Real * c.Real + c.Imaginary * c.Imaginary) * dt;
            return e;
        }

        /// <summary>Coupled-mode solution (RK4 in z, per time sample, no dispersion) of three tones a1, a2 and the idler a3 at 2 w1 - w2 for the equation dA/dz = i g |A|^2 A of a field with a fixed circular polarisation.</summary>
        private static double PredictedIdlerEnergy(PulseField p, double g, double z, double halfWidthHz)
        {
            var a1 = ToneEnvelope(p, L1, halfWidthHz); var a2 = ToneEnvelope(p, L2, halfWidthHz); var tt = p.Grid.Time; double dt = tt[1] - tt[0], e = 0;
            var I = System.Numerics.Complex.ImaginaryOne;
            for (int k = 0; k < a1.Length; k++)
            {
                var y = new[] { a1[k], a2[k], System.Numerics.Complex.Zero };
                System.Numerics.Complex[] F(System.Numerics.Complex[] v)
                {
                    var A = v[0]; var B = v[1]; var C = v[2]; double pa = A.Real * A.Real + A.Imaginary * A.Imaginary, pb = B.Real * B.Real + B.Imaginary * B.Imaginary, pc = C.Real * C.Real + C.Imaginary * C.Imaginary;
                    return new[] { I * g * ((pa + 2 * pb + 2 * pc) * A + 2 * B * C * System.Numerics.Complex.Conjugate(A)), I * g * ((pb + 2 * pa + 2 * pc) * B + A * A * System.Numerics.Complex.Conjugate(C)), I * g * ((pc + 2 * pa + 2 * pb) * C + A * A * System.Numerics.Complex.Conjugate(B)) };
                }
                const int steps = 200; double h = z / steps;
                for (int m = 0; m < steps; m++)
                {
                    var k1 = F(y); var k2 = F(Add(y, k1, h / 2)); var k3 = F(Add(y, k2, h / 2)); var k4 = F(Add(y, k3, h));
                    for (int q = 0; q < 3; q++) y[q] += h / 6 * (k1[q] + 2 * k2[q] + 2 * k3[q] + k4[q]);
                }
                e += (y[2].Real * y[2].Real + y[2].Imaginary * y[2].Imaginary) * dt;
            }
            return e;
        }
        private static System.Numerics.Complex[] Add(System.Numerics.Complex[] y, System.Numerics.Complex[] k, double h) => new[] { y[0] + h * k[0], y[1] + h * k[1], y[2] + h * k[2] };

        [Test(Reference = "Kerr four-wave mixing in an isotropic medium (Agrawal, Nonlinear Fiber Optics, ch. 10; Boyd, Nonlinear Optics, sect. 4.2 for the circular-basis form): two tones of the same circular helicity obey the scalar equation dA/dz = i (2 gamma / 3) |A|^2 A and their idler 2 w1 - w2 has that helicity; " +
            "tones of opposite helicity have P(w) ~ (E1 . E1) E2* + 2 (E1 . E2*) E1 = 0 at 2 w1 - w2 (both dot products of a circular vector with a circular vector of the same sense vanish: e_R . e_R = 0), so no idler. Coupled-mode reference: the three-tone equations solved per time sample (RK4)",
            Tolerance = "5 % of the idler energy against the coupled-mode solution at two powers (0.1 % at 300 W, 0.5 % at 600 W measured), helicity of the idler within 1e-3 of the pumps', opposite helicity: idler energy below 2e-3 of the same-helicity idler (0.94e-3 measured: the tail of the SPM-broadened tone 1, which has tone 1's helicity)")]
        public void CircularKerrFwm_IdlerFollowsTheSelectionRule_AndTheCoupledModeSolution()
        {
            double g = 1e-3, z = 1.0, lam3 = 2 * Math.PI * 299792458.0 / (2 * W(L1) - W(L2)), hw = 3e12;
            double same600 = 0;
            foreach (double power in new[] { 300.0, 600.0 })
            {
                var r = TwoToneRun("rcp", false, 1, z, g, power);
                double e2 = ToneEnergy(r.Output, L2, hw), e3 = ToneEnergy(r.Output, lam3, hw), pred = PredictedIdlerEnergy(r.Input, 2.0 / 3 * g, z, hw);
                var b3 = Band(r.Output, lam3, hw); var bp = Band(r.Output, L1, hw);
                Console.WriteLine($"    same helicity, {power} W: idler / tone 2 {e3 / e2:E3}, engine {e3:E4} J, coupled-mode {pred:E4} J (ratio {e3 / pred:F4}); idler helicity S3/S0 {b3.s3 / b3.s0:F4}, pump {bp.s3 / bp.s0:F4}");
                Assert.Close(pred, e3, 0.05, 0, "idler energy against the coupled-mode solution at " + power + " W");
                Assert.Close(bp.s3 / bp.s0, b3.s3 / b3.s0, 1e-3, 0, "the idler has the helicity of the pumps");
                if (power == 600) same600 = e3;
            }
            var opp = TwoToneRun("45", true, 1, z, g, 600);
            var p1 = Band(opp.Output, L1, hw); var p2 = Band(opp.Output, L2, hw);
            Assert.True(p1.s3 / p1.s0 > 0.99 && p2.s3 / p2.s0 < -0.99, $"the plate makes the tones circular with opposite helicity: {p1.s3 / p1.s0:F4}, {p2.s3 / p2.s0:F4}");
            double eo = ToneEnergy(opp.Output, lam3, hw);
            Console.WriteLine($"    opposite helicity (tone 1 S3/S0 {p1.s3 / p1.s0:F4}, tone 2 {p2.s3 / p2.s0:F4}): idler energy {eo:E3} J = {eo / same600:E3} of the same-helicity idler");
            Assert.Less(eo / same600, 2e-3, "no idler for opposite helicity");
        }

        private static JsonObject Part(string id, double lengthM, bool first)
        {
            var e = O("id", id, "type", "bulk", "material", "air", "lengthM", lengthM, "nonlinear", true, "ionization", true,
                "transverse", O("model", "radial", "points", 256, "radiusM", 2e-3));
            if (first) e.Set("beam", O("kind", "gaussian", "w0M", 0.5e-3, "zWaistM", 0.0));
            return e;
        }

        [Test(Slow = true,
            Reference = "intensity clamping of a femtosecond filament in air at 800 nm: 'balance clamps the filaments intensity to typically 50 TW/cm2' (= 5e13 W/cm2), Mongin, Schubert, Berti, Kasparian and Wolf, arXiv:1704.04015 (2016), introduction, citing Kasparian, Sauerbrey and Chin, Appl. Phys. B 71, 877 (2000) and Becker et al., Appl. Phys. B 73, 287 (2001) (read 2026-12-21; Couairon and Mysyrowicz, Phys. Rep. 441, 47 (2007) was not reachable). " +
            "The value depends on the model: the ionisation rate (ADK here), the pulse, the focusing and the intensity proxy (peak fluence / (1.064 tau) of the input pulse length, which neglects the plasma's shortening of the pulse), so the gate is a loose range",
            Tolerance = "clamped intensity within a factor 5 of 5e13 W/cm2 (measured 3.0e13: 0.6 of it); the peak is steady (spread below 15 %) over 0.55-0.65 m")]
        public void Filament_InAir_IntensityIsClampedNearThePublishedValue()
        {
            var peaks = new System.Collections.Generic.List<double>(); double rho = 0;
            // one propagation read at 0.55, 0.60 and 0.65 m: the cell is cut there (the field carries over; the plasma starts afresh at each time window, so
            // nothing is remembered from one part to the next), instead of three runs from 0 (1.8 m of propagation for 0.65 m)
            var o = O("format", "ultrafast-system", "version", 2, "name", "fil");
            o.Set("elements", A(Part("s", 0.55, true), Part("s2", 0.05, false), Part("s3", 0.05, false)));
            var run = O("format", "ultrafast-run", "version", 2);
            run.Set("pulse", O("shape", "gaussian", "centerWavelengthM", 800e-9, "durationFwhmS", 40e-15, "energyJ", 1e-3));
            var records = Simulation.Run(SystemDescription.FromJson(o), Specs.RunSpec.FromJson(run)).Records;
            double z = 0;
            foreach (var (rec, len) in records.Zip(new[] { 0.55, 0.05, 0.05 }, (r, l) => (r, l)))
            {
                z += len;
                double iWcm2 = rec.Values["peakFluenceOutJPerM2"] / (1.064 * 40e-15) * 1e-4; rho = Math.Max(rho, rec.Values["peakElectronDensityM3"]);
                Console.WriteLine($"    L {z:F2} m: peak intensity (proxy) {iWcm2:E3} W/cm2, peak electron density {rec.Values["peakElectronDensityM3"]:E2} m^-3");
                peaks.Add(iWcm2);
            }
            double mean = peaks.Average();
            Assert.Greater(mean, 5e13 / 5, "clamped intensity above a fifth of the published value");
            Assert.Less(mean, 5e13 * 5, "clamped intensity below five times the published value");
            Assert.Less((peaks.Max() - peaks.Min()) / mean, 0.15, "the intensity stays clamped over 10 cm");
            Assert.Greater(rho, 1e21, "plasma density of the filament (1e16 to 1e17 per cm3 reported for air)");
        }
    }
}
