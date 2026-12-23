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
    /// <summary>The dispersive solver of the "bidirectional" element ("dispersion": "full", docs/reference/bidirectional.md#dispersion).</summary>
    [TestArea("Nonlinear propagation")]
    public class BidirectionalDispersionTests
    {
        private const double N = 1.45, Lambda = 1030e-9, N2 = 3e-20, Area = 1e-10;
        private const double V = C / N;

        private static JsonObject Element(string material, double length, params object[] kv)
        {
            var e = O("id", "x", "type", "bidirectional", "material", material, "lengthM", length, "dispersion", "full");
            foreach (var p in O(kv)) e.Set(p.Key, p.Value);
            return e;
        }

        private static JsonObject Kerr() => O("kind", "constant", "areaM2", Area);

        private static RunResult Run(JsonObject element, JsonObject pulse, int n, double window, JsonObject flat = null, double tolerance = 0, JsonObject physics = null)
        {
            var sys = O("format", "ultrafast-system", "version", 2, "name", "t", "materials",
                O("flat", flat ?? FlatMaterial(N2, N), "vac", FlatMaterial(0, 1.0)));
            sys.Set("elements", A(element));
            var extra = O("grid", O("n", n, "windowS", window, "auto", false));
            if (tolerance > 0) extra.Set("stepper", O("tolerance", tolerance));
            if (physics != null) extra.Set("physics", physics);
            return Go(SystemDescription.FromJson(sys), Spec(pulse, extra));
        }

        private static double Sq(Complex z) => z.Real * z.Real + z.Imaginary * z.Imaginary;

        private static double Silica(double omega) => MaterialLibrary.BuiltIn("FusedSilica").IndexAt(omega);

        /// <summary>Largest |a - b| in time over the peak of the reference field.</summary>
        private static double Difference(Complex[] a, Complex[] b, double peak) => a.Zip(b, (x, y) => (x - y).Magnitude).Max() / peak;

        [Test(Reference = "Airy function of a lossless Fabry-Perot with the material index at every frequency", Tolerance = "1e-10")]
        public void Dispersive_FabryPerot_IsTheAiryFunctionOfTheMaterialIndex()
        {
            const double L = 1e-3, R = 0.3;
            foreach (bool fresnel in new[] { false, true })
                foreach (var output in new[] { "transmitted", "reflected" })
                {
                    var el = Element("FusedSilica", L, "nonlinear", false, "output", output, "medium", "vac");
                    if (!fresnel) { el.Set("frontReflectance", R); el.Set("backReflectance", R); }
                    var r = Run(el, Gauss(Lambda, 30e-15, 1e-9), 32768, 150e-12);
                    var g = r.Output.Grid;
                    double k0 = r.Records[0].Values["referenceWavenumberPerM"], v = r.Records[0].Values["groupVelocityMPerS"];
                    double peak = r.Input.Ax.Max(z => Sq(z)), worst = 0; int bins = 0;
                    for (int i = 0; i < g.N; i++)
                    {
                        if (Sq(r.Input.Ax[i]) < 1e-6 * peak) continue;
                        double w = g.OmegaAbsolute[i], n = Silica(w), k = n * w / C, face = fresnel ? (n - 1) / (n + 1) : Math.Sqrt(R);
                        var round = Complex.FromPolarCoordinates(1, 2 * k * L);
                        var denominator = 1 - face * face * round;
                        var expected = output == "transmitted"
                            ? (1 - face * face) * Complex.FromPolarCoordinates(1, (k - k0 - g.OmegaOffset[i] / v) * L) / denominator
                            : -face + (1 - face * face) * face * round / denominator;
                        worst = Math.Max(worst, (r.Output.Ax[i] / r.Input.Ax[i] - expected).Magnitude);
                        bins++;
                    }
                    Assert.Greater(bins, 500, "bins checked");
                    Assert.Less(worst, 1e-10, output + (fresnel ? ", Fresnel" : ", R = 0.3") + ": field ratio minus the Airy function");
                }
        }

        [Test(Reference = "Coupled-mode theory of a uniform Bragg grating (Kogelnik and Shank 1972) with the detuning k(w) - pi / period of the material", Tolerance = "1e-10 absolute")]
        public void Dispersive_UniformGrating_IsTheCoupledModeResultWithTheExactDetuning()
        {
            const double L = 5e-3;
            double kappa = 2 / L, dn = kappa * Lambda / Math.PI;
            var r = Run(Element("FusedSilica", L, "nonlinear", false, "frontReflectance", 0.0, "backReflectance", 0.0, "output", "reflected", "zNodes", 8,
                "grating", O("braggWavelengthM", Lambda, "indexModulation", dn)), Gauss(Lambda, 20e-12, 1e-9), 16384, 400e-12);
            Assert.Close(8, r.Records[0].Values["zNodes"], 0, 0, "nodes");
            var g = r.Output.Grid;
            double k = dn * g.ReportOmega / (2 * C), period = Lambda / (2 * Silica(2 * Math.PI * C / Lambda));
            double peak = r.Input.Ax.Max(z => Sq(z)), worst = 0; int outside = 0;
            for (int i = 0; i < g.N; i++)
            {
                if (Sq(r.Input.Ax[i]) < 1e-6 * peak) continue;
                double w = g.OmegaAbsolute[i], sigma = Silica(w) * w / C - Math.PI / period;
                Complex s = Complex.Sqrt(k * k - sigma * sigma), sh = Complex.Sinh(s * L), ch = Complex.Cosh(s * L);
                worst = Math.Max(worst, Math.Abs(Sq(r.Output.Ax[i]) / Sq(r.Input.Ax[i]) - (sh * sh / (ch * ch - sigma * sigma / (k * k))).Real));
                if (Math.Abs(sigma) > 2.5 * k) outside++;
            }
            Assert.Greater(outside, 10, "the spectrum reaches well outside the stop band");
            Assert.Less(worst, 1e-10, "difference from coupled-mode reflectance");
        }

        [Test(Reference = "Without backward waves the equations are the dispersive nonlinear Schroedinger equation of a bulk element", Tolerance = "1e-6 of the peak field")]
        public void Dispersive_ForwardOnly_EqualsTheBulkElement()
        {
            const double L = 5e-3, energy = 1.4e-8;
            var bi = Run(Element("FusedSilica", L, "raman", false, "frontReflectance", 0.0, "backReflectance", 0.0, "beam", Kerr()), Gauss(Lambda, 30e-15, energy), 4096, 8e-12);
            var bulk = Run(O("id", "x", "type", "bulk", "material", "FusedSilica", "raman", false, "lengthM", L, "beam", Kerr(), "selfSteepening", false),
                Gauss(Lambda, 30e-15, energy), 4096, 8e-12, null, 1e-9, O("raman", false));
            var b = bulk.Output.TemporalAx();
            Assert.Greater(bulk.Records[0].BIntegralRad, 2, "the Kerr effect is large");
            Assert.Less(Difference(bi.Output.TemporalAx(), b, b.Max(z => z.Magnitude)), 1e-6, "field difference / peak field");
            Assert.Close(bulk.Records[0].BIntegralRad, bi.Records[0].BIntegralRad, 1e-3, 0, "B-integral");
            Assert.Less(bi.Records[0].Values["dispersiveSolverError"], 1e-4, "solver error estimate below the warning level");
        }

        private const double T0 = 50e-15, Beta2 = -2e-26;
        private static double SolitonLength => T0 * T0 / Math.Abs(Beta2);

        /// <summary>Error of a fundamental soliton after <paramref name="lengths"/> dispersion lengths, over its peak field.</summary>
        private static double SolitonError(double lengths, int nodes)
        {
            double w0 = W(Lambda), gamma = w0 * N2 / (C * Area), p0 = Math.Abs(Beta2) / (gamma * T0 * T0), L = lengths * SolitonLength;
            var glass = O("index", O("kind", "expression", "expr", "c*(k0 + k1*(omega - w0) + 0.5*b2*(omega - w0)^2)/omega",
                "params", O("k0", N * w0 / C, "k1", N / C, "b2", Beta2, "w0", w0)), "n2", N2);
            var r = Run(Element("flat", L, "frontReflectance", 0.0, "backReflectance", 0.0, "beam", Kerr(), "zNodes", nodes),
                O("shape", "sech2", "centerWavelengthM", Lambda, "durationFwhmS", 2 * Math.Log(1 + Math.Sqrt(2)) * T0, "energyJ", 2 * p0 * T0), 1024, 4e-12, glass);
            // the envelope's reference frequency is the grid centre w_c (snapped to the frequency step), and the carrier phase removed is
            // k(w_c) L, as for a bulk element: k(w_c) holds b2 (w_c - w0)^2 / 2 more than the soliton's own frame
            double snap = r.Output.Grid.OmegaCenter - w0;
            var turn = Complex.FromPolarCoordinates(1, lengths / 2 - 0.5 * Beta2 * snap * snap * L);
            var a = r.Input.TemporalAx().Select(z => z * turn).ToArray();
            return Difference(r.Output.TemporalAx(), a, a.Max(z => z.Magnitude));
        }

        [Test(Reference = "Fundamental soliton of the nonlinear Schroedinger equation: A(L) = A(0) exp(i L / (2 L_D))", Tolerance = "1e-6 of the peak field")]
        public void Dispersive_FundamentalSoliton_KeepsItsShape()
        {
            Assert.Less(SolitonError(5, 400), 1e-6, "difference from the soliton over 5 dispersion lengths");
        }

        [Test(Reference = "Richardson-extrapolated Strang splitting is fourth order: halving the node spacing divides the soliton error by 16", Tolerance = "ratio 12 to 20")]
        public void Dispersive_NodeHalving_ConvergesAtFourthOrder()
        {
            double a = SolitonError(10, 100), b = SolitonError(10, 200), c = SolitonError(10, 400);
            Assert.True(a / b > 12 && a / b < 20, "ratio 100 / 200 = " + a / b);
            Assert.True(b / c > 12 && b / c < 20, "ratio 200 / 400 = " + b / c);
        }

        [Test(Reference = "The two solvers of the same equations without dispersion", Tolerance = "2e-5 of the input peak field (second-order grating splitting of the time-domain solver)")]
        public void Dispersive_NoDispersionLimit_AgreesWithTheTimeDomainSolver()
        {
            const double L = 2e-4;
            double kappa = 1.5 / L, dn = kappa * Lambda / Math.PI, k0 = N * W(Lambda) / C, energy = 4.4e-7;
            foreach (var output in new[] { "transmitted", "reflected" })
            {
                JsonObject El(string dispersion)
                {
                    var e = Element("flat", L, "frontReflectance", 0.04, "backReflectance", 0.04, "beam", Kerr(), "output", output,
                        "grating", O("periodM", Math.PI / (k0 - 0.3 * kappa), "indexModulation", dn),
                        "counterPulse", O("shape", "gaussian", "durationFwhmS", 300e-15, "energyJ", 0.7 * energy));
                    e.Set("dispersion", dispersion);
                    return e;
                }
                var full = Run(El("full"), Gauss(Lambda, 300e-15, energy), 4096, 16e-12);
                var march = Run(El("none"), Gauss(Lambda, 300e-15, energy), 4096, 16e-12);
                double peak = full.Input.TemporalAx().Max(z => z.Magnitude);
                Assert.Greater(full.Records[0].BIntegralRad, 0.3, "Kerr acts");
                Assert.Less(Difference(full.Output.TemporalAx(), march.Output.TemporalAx(), peak), 2e-5, output + " field");
            }
        }

        [Test(Reference = "Counter-propagating cross-phase modulation without dispersion: phase = gamma v E_counter", Tolerance = "1e-6")]
        public void Dispersive_CounterPropagatingXpm_IsGammaVTimesTheEnergy()
        {
            const double L = 5e-4;
            JsonObject El(double energy) => Element("flat", L, "frontReflectance", 0.0, "backReflectance", 0.0, "beam", Kerr(),
                "counterPulse", O("shape", "gaussian", "durationFwhmS", 100e-15, "energyJ", energy));
            var with = Run(El(1e-6), Gauss(Lambda, 100e-15, 1e-9), 2048, 8e-12);
            var without = Run(El(1e-30), Gauss(Lambda, 100e-15, 1e-9), 2048, 8e-12);
            var g = with.Output.Grid;
            double gamma = g.ReportOmega * N2 / (C * Area), expected = gamma * V * with.Records[0].Values["counterEnergyJ"];
            Assert.Greater(expected, 0.1, "a phase worth measuring (rad)");
            var a = with.Output.TemporalAx(); var b = without.Output.TemporalAx();
            double peak = b.Max(z => Sq(z)), error = 0;
            for (int i = 0; i < g.N; i++)
                if (Sq(b[i]) > 1e-3 * peak) error = Math.Max(error, Math.Abs((a[i] * Complex.Conjugate(b[i])).Phase / expected - 1));
            Assert.Less(error, 1e-6, "relative XPM phase error");
        }

        [Test(Reference = "Energy conservation of the lossless coupled-mode equations; the loss budget closes", Tolerance = "1e-8; ledger 1e-12")]
        public void Dispersive_Energy_InputPlusCounterEqualsTransmittedPlusReflected()
        {
            const double L = 2e-3;
            var r = Run(Element("FusedSilica", L, "raman", false, "beam", Kerr(), "zNodes", 400,
                "grating", O("braggWavelengthM", 1030.5e-9, "indexModulation", 3 / L * Lambda / Math.PI),
                "counterPulse", O("shape", "gaussian", "durationFwhmS", 300e-15, "energyJ", 5e-8, "delayS", 1e-12)),
                Gauss(Lambda, 300e-15, 2.4e-7), 4096, 40e-12);
            var rec = r.Records[0];
            double ein = r.Input.TotalEnergyJ(), ec = rec.Values["counterEnergyJ"], et = rec.Values["transmittedEnergyJ"], er = rec.Values["reflectedEnergyJ"];
            Assert.Greater(rec.BIntegralRad, 1, "Kerr acts");
            Assert.Greater(er, 0.1 * ein, "the grating reflects");
            Assert.Close(ein + ec, et + er, 1e-8, 0, "energy");
            Assert.Close(rec.EnergyInJ - rec.EnergyOutJ, rec.LossJ.Values.Sum(), 0, 1e-12 * ein, "ledger");
        }

        private static string Refusal(JsonObject element, JsonObject pulse, int n = 1024, double window = 4e-12)
        {
            try { Run(element, pulse, n, window); }
            catch (Exception ex) { return ex.Message; }
            return "";
        }

        [Test]
        public void Dispersive_StrongNonlinearResonance_IsRefusedByName()
        {
            // a 10 ps pulse resonates in a 0.1 mm cavity (round trip 1 ps); one pass of its peak gives a B-integral of 1 rad
            double L = 282 * Lambda / (2 * N);      // on resonance at the carrier
            double power = 1 / (W(Lambda) * N2 / (C * Area) * L);
            var message = Refusal(Element("flat", L, "frontReflectance", 0.9, "backReflectance", 0.9, "beam", Kerr()), Gauss(Lambda, 10e-12, 1.064 * power * 10e-12), 2048, 200e-12);
            Assert.True(message.Contains("did not converge"), "message: " + message);
        }

        [Test]
        public void DispersionNone_Off_IsBitIdentical()
        {
            JsonObject El() => O("id", "x", "type", "bidirectional", "material", "FusedSilica", "raman", false, "lengthM", 2e-4, "beam", Kerr());
            var off = El(); off.Set("dispersion", "none");
            var a = Run(El(), Gauss(Lambda, 100e-15, 1e-8), 1024, 4e-12);
            var b = Run(off, Gauss(Lambda, 100e-15, 1e-8), 1024, 4e-12);
            Assert.True(a.Output.Ax.SequenceEqual(b.Output.Ax), "identical arrays");
        }

        [Test]
        public void Dispersion_Errors()
        {
            void Has(string message, string part) => Assert.True(message.Contains(part), "expected \"" + part + "\" in: " + message);
            var pulse = Gauss(Lambda, 100e-15, 1e-9);
            JsonObject El(params object[] kv) => Element("flat", 1e-4, kv);
            var none = El("zNodes", 8); none.Set("dispersion", "none");
            Has(Refusal(none, pulse), "only with dispersion");
            Has(Refusal(El("zNodes", 7), pulse), "even zNodes");
            Has(Refusal(El("zNodes", 10000000), pulse), "above 2 GiB");
            var shortPulse = Run(Element("FusedSilica", 1e-3, "raman", false), Gauss(Lambda, 10e-15, 1e-9), 1024, 2e-12);
            Assert.False(shortPulse.Warnings.Any(w => w.Contains("neglects group-velocity dispersion")), "no dispersion warning with full");
        }
    }
}
