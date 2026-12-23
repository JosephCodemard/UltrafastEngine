// YudinIvanovTests.cs -- the Yudin-Ivanov sub-cycle birth shape of a PPT channel (ionization.subCycle; Physics/TunnelRates.cs).
// Reference: Yudin and Ivanov, Phys. Rev. A 64, 013409 (2001), eq. 1-2 as quoted in arXiv:2103.03091; only the exponents are used.
using System;
using UltrafastEngine.Physics;
using UltrafastEngine.Results;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Photo-ionisation and plasma")]
    public class YudinIvanovTests
    {
        private const double IpAr = 15.760, AuField = 5.14220674763e11, AuTime = 2.4188843265857e-17;
        private static readonly double IpAu = IpAr * 1.602176634e-19 / 4.3597447222071e-18;

        [Test(Reference = "sigma0 F^2 / omega^3 = (2 kappa^3 / 3F) g(gamma) (the PPT exponent) and sigma1 = the PPT alpha", Tolerance = "1e-12")]
        public void Exponents_EqualThePptExponentAndAlpha()
        {
            double w = W(800e-9) * AuTime, kappa = Math.Sqrt(2 * IpAu);
            foreach (double g in new[] { 0.1, 1.0, 5.0 })
            {
                double F = w * kappa / g, sq = Math.Sqrt(1 + g * g);
                double lnC = Math.Log(1 + 2 * g * sq + 2 * g * g);
                double sigma0 = 0.5 * (g * g + 0.5) * lnC - 0.5 * g * sq, sigma1 = lnC - 2 * g / sq;
                double asg = Math.Log(g + sq), gg = 3 / (2 * g) * ((1 + 1 / (2 * g * g)) * asg - sq / (2 * g));
                Assert.Close(2 * kappa * kappa * kappa / (3 * F) * gg, sigma0 * F * F / (w * w * w), 1e-12, 0, "crest exponent at gamma " + g);
                Assert.Close(2 * (asg - g / sq), sigma1, 1e-12, 0, "sigma1 = alpha at gamma " + g);
                Assert.Close(sigma1, YudinIvanovRate.SigmaOne(g), 1e-12, 0, "engine sigma1 at gamma " + g);
            }
        }

        [Test(Reference = "f = <2 sin^2 phi> with weight exp(-b sin^2 phi) = 1 - I1(b/2) / I0(b/2) (quadrature)", Tolerance = "1e-10")]
        public void DriftFraction_ClosedFormEqualsQuadrature()
        {
            foreach (double b in new[] { 0.01, 1.0, 10.0, 100.0, 1e4 })
            {
                // the weight is symmetric about 0 and pi/2 and negligible beyond sin^2 phi = 60 / b
                double hi = b > 60 ? Math.Asin(Math.Sqrt(60 / b)) : Math.PI / 2;
                int m = 2000; double h = hi / m, num = 0, den = 0;
                for (int j = 0; j <= m; j++)
                {
                    double phi = j * h, s = Math.Sin(phi), w = Math.Exp(-b * s * s), c = j == 0 || j == m ? 1 : (j % 2 == 1 ? 4 : 2);
                    num += c * 2 * s * s * w; den += c * w;
                }
                Assert.Close(num / den, YudinIvanovRate.DriftFraction(b), 1e-10, 0, "b = " + b);
            }
        }

        [Test(Reference = "asymptotic I1/I0 = 1 - 1/(2x) - 1/(8x^2): b f -> 1; series: 1 - f -> b/4 ... b/2", Tolerance = "within 1/b and b^2")]
        public void DriftFraction_Limits()
        {
            foreach (double b in new[] { 1e3, 1e4 })
                Assert.Close(1, b * YudinIvanovRate.DriftFraction(b), 0, 1.0 / b, "b f at b = " + b);
            double small = 1e-3;
            // 1 - f = I1(b/2)/I0(b/2) = b/4 - b^3/128 + ...
            Assert.Close(small / 4, 1 - YudinIvanovRate.DriftFraction(small), 0, small * small, "1 - f at b = 1e-3");
        }

        [Test(Reference = "derived: with x = 3F/kappa^3, f_YI = x + x^2/2 (the Bessel asymptotics at b = 1/x) and, from the Gaussian integral of the ADK rate W(F cos phi), "
            + "f_qs = x + (p - 7/2) x^2 / 2 with p = 2n* - 1, so (f_YI - f_qs) / x^2 -> (9/2 - p) / 2", Tolerance = "1 % after removing the O(x) term (x = 0.01 and 0.005, gamma = 0.001)")]
        public void TunnelLimit_AgreesWithTheQuasiStaticDriftFraction()
        {
            double kappa = Math.Sqrt(2 * IpAu), p = 2 / kappa - 1;
            double Diff(double x)
            {
                double F = x * kappa * kappa * kappa / 3, w = 0.001 * F / kappa;   // gamma = w kappa / F = 0.001
                double lambda = 2 * Math.PI * C * AuTime / w, e0 = F * AuField;
                var ppt = new PptRate(IpAr, W(lambda), 1, 1, 1);
                double yi = BirthPhase.DriftFraction(new YudinIvanovRate(ppt), e0), qs = BirthPhase.DriftFraction(ppt, e0);
                Console.WriteLine($"    x = {x}: f_YI / x = {yi / x:G7}, f_qs / x = {qs / x:G7}");
                Assert.Close(1, yi / x, 2 * x, 0, "f_YI -> 3F/kappa^3"); Assert.Close(1, qs / x, 2 * x, 0, "f_qs -> 3F/kappa^3");
                return (yi - qs) / (x * x);
            }
            double d = 2 * Diff(0.005) - Diff(0.01);
            Assert.Close((4.5 - p) / 2, d, 0.01, 0, "next-order difference (f_YI - f_qs) / x^2");
        }

        private static RunResult Cell(bool carrier, string subCycle, double cep = 0)
        {
            var o = O("format", "ultrafast-system", "version", 2, "name", "cell", "materials", O("gas", O("gas", O("species", "Ar", "pressureBar", 1.0), "n2", 0.0)));
            var ion = O("model", "ppt", "avalanche", false, "recombinationTimeS", 1e30, "skipNegligible", false, "collisionTimeS", 1e-3);
            if (subCycle != null) ion.Set("subCycle", subCycle);
            o.Set("elements", A(O("id", "cell", "type", "bulk", "material", "gas", "lengthM", 2e-8, "beam", O("kind", "constant", "areaM2", 1e-7), "ionization", ion)));
            var run = O("format", "ultrafast-run", "version", 2, "physics", carrier ? O("selfSteepening", false, "fieldMode", "carrier", "fieldHarmonic", 24) : O("selfSteepening", false), "stepper", O("tolerance", 1e-10));
            // 1e14 W/cm^2 peak in 1e-7 m^2
            var pulse = Gauss(800e-9, 30e-15, 1e18 * 1e-7 * 30e-15 / Math.Sqrt(4 * Math.Log(2) / Math.PI));
            pulse.Set("cepRad", cep);
            run.Set("pulse", pulse);
            return Simulation.Run(SystemDescription.FromJson(o), Specs.RunSpec.FromJson(run));
        }

        [Test(Reference = "direct quadrature of W(t) = W_PPT(I(t)) S(b(I(t)), sin^2(w t + CEP)) over the analytic Gaussian pulse, n (1 - exp(-int W dt)); S averages to 1 over a cycle", Tolerance = "1e-3")]
        public void CarrierResolved_DensityIsTheShapedPptRateOfTheFieldPhase()
        {
            var yi = new YudinIvanovRate(new PptRate(IpAr, W(800e-9), 1, 1, 1));
            double rhoN = 1e5 / (1.380649e-23 * 293.15), tau = 30e-15, w0 = W(800e-9);
            foreach (double cep in new[] { 0.0, Math.PI / 2 })
            {
                int m = 200000; double dt = 200e-15 / m, s = 0, plain = 0;
                for (int i = 0; i < m; i++)
                {
                    double t = -100e-15 + (i + 0.5) * dt, I = 1e18 * Math.Exp(-4 * Math.Log(2) * t * t / (tau * tau)), sn = Math.Sin(w0 * t + cep);
                    s += yi.Rate(I) * YudinIvanovRate.Shape(yi.B(I), sn * sn) * dt; plain += yi.Rate(I) * dt;
                }
                double want = rhoN * (1 - Math.Exp(-s)), got = Cell(true, "yudinIvanov", cep).Records[0].Values["peakElectronDensityM3"];
                Console.WriteLine($"    CEP {cep:F3}: carrier-resolved {got:G7}, quadrature {want:G7}, against the cycle-averaged PPT density {got / (rhoN * (1 - Math.Exp(-plain))) - 1:E2}");
                Assert.Close(want, got, 1e-3, 0, "carrier-resolved density, CEP " + cep);
            }
        }

        [Test(Reference = "the envelope model takes the cycle-averaged PPT rate: the shape changes only the drift energy", Tolerance = "bit identical density")]
        public void Envelope_DensityDoesNotDependOnTheShape()
        {
            Assert.True(Cell(false, null).Records[0].Values["peakElectronDensityM3"] == Cell(false, "yudinIvanov").Records[0].Values["peakElectronDensityM3"], "density");
        }

        [Test(Reference = "regression: ionization.subCycle quasiStatic is the default", Tolerance = "bit identical")]
        public void QuasiStaticDefault_IsBitIdentical()
        {
            foreach (bool carrier in new[] { false, true })
            {
                var a = Cell(carrier, null); var b = Cell(carrier, "quasiStatic");
                for (int i = 0; i < a.Output.Grid.N; i++) Assert.True(a.Output.Ax[i] == b.Output.Ax[i], "field at " + i);
                Assert.True(a.Records[0].Values["peakElectronDensityM3"] == b.Records[0].Values["peakElectronDensityM3"], "density");
            }
        }
    }
}
