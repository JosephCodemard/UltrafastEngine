using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    /// <summary>Chirped and apodised gratings of the "bidirectional" element (docs/reference/bidirectional.md).</summary>
    [TestArea("Nonlinear propagation")]
    public class ChirpedGratingTests
    {
        private const double N = 1.45, Lambda = 1030e-9, V = C / N;

        /// <summary>chirpMPerM of a grating with q = d(pi / period)/dz = -2 pi n C / lambda^2; a positive chirp gives q &lt; 0.</summary>
        private static double Chirp(double absQ) => absQ * Lambda * Lambda / (2 * Math.PI * N);

        private static JsonObject Element(double length, JsonObject grating, params object[] kv)
        {
            var e = O("id", "x", "type", "bidirectional", "material", "flat", "lengthM", length,
                "frontReflectance", 0.0, "backReflectance", 0.0, "output", "reflected", "grating", grating);
            foreach (var p in O(kv)) e.Set(p.Key, p.Value);
            return e;
        }

        private static RunResult Run(JsonObject element, JsonObject pulse, int n, double window)
        {
            var sys = O("format", "ultrafast-system", "version", 2, "name", "t", "materials", O("flat", FlatMaterial(0, N)));
            sys.Set("elements", A(element));
            return Go(SystemDescription.FromJson(sys), Spec(pulse, O("grid", O("n", n, "windowS", window, "auto", false))));
        }

        private static double Sq(Complex z) => z.Real * z.Real + z.Imaginary * z.Imaginary;

        /// <summary>Reflection of a grating by a product of uniform sections for [f, b] (the fields with half the grating phase removed,
        /// which are continuous across sections): b(L) = 0 gives r = -T21 / T22.</summary>
        private static Complex TransferMatrix(int sections, double length, double k, Func<double, double> period, Func<double, double> kappa)
        {
            double h = length / sections;
            Complex m11 = 1, m12 = 0, m21 = 0, m22 = 1;
            for (int j = 0; j < sections; j++)
            {
                double z = (j + 0.5) * h, kc = kappa(z), sigma = k - Math.PI / period(z), s2 = kc * kc - sigma * sigma, c, s;
                if (s2 > 0) { double w = Math.Sqrt(s2); c = Math.Cosh(w * h); s = Math.Sinh(w * h) / w; }
                else { double w = Math.Sqrt(-s2); c = Math.Cos(w * h); s = w == 0 ? h : Math.Sin(w * h) / w; }
                Complex t11 = new Complex(c, sigma * s), t12 = new Complex(0, kc * s), t21 = new Complex(0, -kc * s), t22 = new Complex(c, -sigma * s);
                Complex a11 = t11 * m11 + t12 * m21, a12 = t11 * m12 + t12 * m22;
                m21 = t21 * m11 + t22 * m21; m22 = t21 * m12 + t22 * m22; m11 = a11; m12 = a12;
            }
            return -m21 / m22;
        }

        private static double RaisedCosine(double z, double length, double flat)
        {
            double x = Math.Abs(z - 0.5 * length) / (0.5 * length);
            if (x <= flat) return 1;
            double c = Math.Cos(0.5 * Math.PI * (x - flat) / (1 - flat));
            return c * c;
        }

        [Test(Reference = "Piecewise-uniform transfer matrix (method of Yamada and Sakuda, Appl. Opt. 26, 3474 (1987)) and the Landau-Zener reflectance 1 - exp(-pi kappa^2 / |q|) of a linear chirp, q taken where each frequency is resonant", Tolerance = "reflectance 1e-6, field 1e-4; 2e-4 to Landau-Zener")]
        public void ChirpedGrating_TimeDomainSolver_MatchesTheTransferMatrix()
        {
            // The Landau-Zener value is asymptotic: the crossing must be far from the ends. Here |delta| / kappa = 40 at the ends
            // (the transfer matrix itself is 7e-4 from it at 20). The period, not pi / period, is linear, so q = |d(pi / period)/dz|
            // grows as omega^2 along the band: q(omega) = q (omega / carrier)^2.
            const double L = 8e-4, q = 1e9, flat = 0.5;
            double kappa = Math.Sqrt(0.1 * q), dn = kappa * Lambda / Math.PI, chirp = Chirp(q);
            var r = Run(Element(L, O("braggWavelengthM", Lambda, "indexModulation", dn, "chirpMPerM", chirp,
                "apodization", O("kind", "raisedCosine", "flatFraction", flat))), Gauss(Lambda, 60e-15, 1e-9), 4096, 40e-12);
            var g = r.Output.Grid;
            double k0dn = dn * g.ReportOmega / (2 * C), centre = Lambda / (2 * N), slope = chirp / (2 * N), swept = q * L / 2 * V;
            double worstR = 0, worstField = 0, worstLz = 0; int bins = 0;
            for (int i = 0; i < g.N; i++)
            {
                if (Math.Abs(g.OmegaAbsolute[i] - g.ReportOmega) > swept / 8) continue;
                var expected = TransferMatrix(32000, L, N * g.OmegaAbsolute[i] / C, z => centre + slope * (z - L / 2),
                    z => k0dn * RaisedCosine(z, L, flat));
                var got = r.Output.Ax[i] / r.Input.Ax[i];
                worstR = Math.Max(worstR, Math.Abs(Sq(got) - Sq(expected)));
                worstField = Math.Max(worstField, (got - expected).Magnitude);
                worstLz = Math.Max(worstLz, Math.Abs(Sq(got) - (1 - Math.Exp(-0.1 * Math.PI * Math.Pow(g.ReportOmega / g.OmegaAbsolute[i], 2)))));
                bins++;
            }
            Assert.Greater(bins, 20, "bins checked");
            Assert.Less(worstR, 1e-6, "|r|^2 against the transfer matrix");
            Assert.Less(worstField, 1e-4, "complex r against the transfer matrix");
            Assert.Less(worstLz, 2e-4, "|r|^2 against Landau-Zener");
        }

        [Test]
        public void Grating_ChirpOff_IsBitIdentical()
        {
            const double L = 2e-3;
            var plain = O("braggWavelengthM", 1030.3e-9, "indexModulation", 500 * Lambda / Math.PI);
            var off = O("braggWavelengthM", 1030.3e-9, "indexModulation", 500 * Lambda / Math.PI, "chirpMPerM", 0.0, "apodization", "uniform");
            var a = Run(Element(L, plain), Gauss(Lambda, 1e-12, 1e-9), 2048, 80e-12);
            var b = Run(Element(L, off), Gauss(Lambda, 1e-12, 1e-9), 2048, 80e-12);
            Assert.True(a.Output.Ax.SequenceEqual(b.Output.Ax), "identical arrays");
        }

        [Test(Reference = "Coupled-mode reflectance: a tabulated Bragg wavelength that is constant is the uniform grating; a table that is linear is the linear chirp", Tolerance = "1e-9")]
        public void TabulatedProfiles_EqualTheirAnalyticForms()
        {
            const double L = 4e-4, q = 1e9;
            double dn = Math.Sqrt(0.1 * q) * Lambda / Math.PI, chirp = Chirp(q);
            var pulse = Gauss(Lambda, 60e-15, 1e-9);
            var linear = Run(Element(L, O("braggWavelengthM", Lambda, "indexModulation", dn, "chirpMPerM", chirp,
                "apodization", O("kind", "raisedCosine"))), pulse, 2048, 20e-12);
            // the same raised cosine (Hann) and the same chirp as tables
            var z = new List<double>(); var a = new List<double>();
            for (int i = 0; i <= 4000; i++) { z.Add(L * i / 4000); a.Add(RaisedCosine(z[i], L, 0)); }
            var tabulated = Run(Element(L, O("indexModulation", dn,
                "braggWavelengthProfile", O("zM", new[] { 0.0, L }, "braggWavelengthM", new[] { Lambda - chirp * L / 2, Lambda + chirp * L / 2 }),
                "apodization", O("kind", "table", "zM", z.ToArray(), "values", a.ToArray()))), Gauss(Lambda, 60e-15, 1e-9), 2048, 20e-12);
            double peak = linear.Output.Ax.Max(x => x.Magnitude);
            Assert.Greater(peak, 0, "reflects");
            // the Hann table is linear between points L / 4000 apart: error (pi / 4000)^2 / 2 of the coupling
            Assert.Less(linear.Output.Ax.Zip(tabulated.Output.Ax, (x, y) => (x - y).Magnitude).Max() / peak, 1e-6, "field difference");
        }

        private static string Refusal(JsonObject grating)
        {
            try { Run(Element(1e-4, grating), Gauss(Lambda, 100e-15, 1e-9), 1024, 4e-12); }
            catch (Exception ex) { return ex.Message; }
            return "";
        }

        [Test]
        public void ChirpedGrating_Errors()
        {
            void Has(JsonObject grating, string part)
            {
                var message = Refusal(grating);
                Assert.True(message.Contains(part), "expected \"" + part + "\" in: " + message);
            }
            JsonObject G(params object[] kv)
            {
                var g = O("braggWavelengthM", Lambda, "indexModulation", 1e-4);
                foreach (var p in O(kv)) g.Set(p.Key, p.Value);
                return g;
            }
            JsonObject Profile(double[] z, double[] w) => O("zM", z, "braggWavelengthM", w);
            JsonObject Tabulated(double[] z, double[] w) => O("indexModulation", 1e-4, "braggWavelengthProfile", Profile(z, w));
            var both = new[] { Lambda, Lambda };
            var table = Tabulated(new[] { 0.0, 1e-4 }, both); table.Set("chirpMPerM", 1e-5);
            Has(table, "not both");
            Has(G("braggWavelengthProfile", Profile(new[] { 0.0, 1e-4 }, both)), "without periodM");
            Has(G("chirpMPerM", 1.0), "zero or negative");
            Has(G("apodization", O("kind", "tanh")), "unknown apodization kind");
            Has(G("apodization", O("kind", "gaussian", "fwhmM", 0.0)), "positive fwhmM");
            Has(G("apodization", O("kind", "raisedCosine", "flatFraction", 1.0)), "flatFraction");
            Has(G("apodization", O("kind", "table", "zM", new[] { 0.0, 0.0 }, "values", new[] { 1.0, 1.0 })), "increase strictly");
            Has(G("apodization", O("kind", "table", "zM", new[] { 0.0, 1e-4 }, "values", new[] { 1.0 })), "equal length");
            Has(G("apodization", O("kind", "table", "zM", new[] { 0.0, 5e-5 }, "values", new[] { 1.0, 1.0 })), "cover the medium");
            Has(Tabulated(new[] { 1e-5, 1e-4 }, both), "cover the medium");
            Has(Tabulated(new[] { 0.0, 1e-4 }, new[] { Lambda, -Lambda }), "positive everywhere");
        }
    }
}
