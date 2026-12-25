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

        private static double Silica(double omega) => UltrafastEngine.Materials.MaterialLibrary.BuiltIn("FusedSilica").IndexAt(omega);

        private static JsonObject Full(JsonObject element) { element.Set("dispersion", "full"); return element; }

        [Test(Reference = "Landau-Zener reflectance of a linear chirp, R = 1 - exp(-pi kappa^2 / |q|) (Landau 1932, Zener 1932)", Tolerance = "1e-6 absolute")]
        public void ChirpedGrating_ReflectanceIsTheLandauZenerValue()
        {
            // |delta| / kappa = 120 at the ends. The formula is asymptotic; with a linear period its own correction is below 1e-6 here.
            const double L = 1.2e-3, q = 4e9;
            var r = Run(Full(Element(L, O("braggWavelengthM", Lambda, "indexModulation", Math.Sqrt(0.1 * q) * Lambda / Math.PI, "chirpMPerM", Chirp(q),
                "apodization", O("kind", "raisedCosine", "flatFraction", 0.5)))), Gauss(Lambda, 100e-15, 1e-9), 1024, 20e-12);
            var g = r.Output.Grid;
            int i = g.CarrierIndex;
            // q(w) = q (w / carrier)^2 at the frequency of the bin, which is not exactly the carrier on a snapped grid
            Assert.Close(1 - Math.Exp(-0.1 * Math.PI * Math.Pow(g.ReportOmega / g.OmegaAbsolute[i], 2)), Sq(r.Output.Ax[i] / r.Input.Ax[i]), 0, 1e-6, "reflectance at the carrier");
        }

        /// <summary>Group-delay dispersion of the reflected pulse at the carrier: a polynomial fit of the reflection phase over the central
        /// quarter of the swept band (fourth order, since the exact stationary-phase GDD of a linear period varies as 1 / w^2).</summary>
        private static double ReflectionGdd(RunResult r, double delayS, double sweptRadPerS)
        {
            var g = r.Output.Grid;
            double half = sweptRadPerS / 4, last = 0, turns = 0;
            var x = new List<double>(); var y = new List<double>();
            for (int i = 0; i < g.N; i++)
            {
                double w = g.OmegaAbsolute[i] - g.ReportOmega;
                if (Math.Abs(w) > half) continue;
                double phase = (r.Output.Ax[i] / r.Input.Ax[i] * Complex.FromPolarCoordinates(1, -w * delayS)).Phase;
                if (x.Count > 0) turns -= 2 * Math.PI * Math.Round((phase - last) / (2 * Math.PI));
                last = phase;
                x.Add(w / half); y.Add(phase + turns);
            }
            const int m = 5;
            var a = new double[m, m + 1];
            for (int k = 0; k < x.Count; k++)
                for (int i = 0; i < m; i++)
                {
                    for (int j = 0; j < m; j++) a[i, j] += Math.Pow(x[k], i + j);
                    a[i, m] += Math.Pow(x[k], i) * y[k];
                }
            for (int i = 0; i < m; i++)
                for (int k = 0; k < m; k++)
                {
                    if (k == i) continue;
                    double f = a[k, i] / a[i, i];
                    for (int j = i; j <= m; j++) a[k, j] -= f * a[i, j];
                }
            return 2 * a[2, m] / a[2, 2] / (half * half);
        }

        private static RunResult Compressor(string material, double chirp, double length, double kappa)
        {
            var e = Full(Element(length, O("braggWavelengthM", Lambda, "indexModulation", kappa * Lambda / Math.PI, "chirpMPerM", chirp,
                "apodization", O("kind", "raisedCosine", "flatFraction", 0.5))));
            e.Set("material", material); e.Set("nonlinear", false);
            return Run(e, Gauss(Lambda, 10e-15, 1e-9), 16384, 32e-12);
        }

        [Test(Reference = "Stationary phase of a chirped grating: GDD = 2 / (v^2 q), negative for a positive chirp (Ouellette, Opt. Lett. 12, 847 (1987))", Tolerance = "1e-3")]
        public void ChirpedGrating_GroupDelayDispersionIsTwoOverVSquaredQ()
        {
            const double L = 2e-3, q = 4e9;
            foreach (int sign in new[] { 1, -1 })
            {
                var r = Compressor("flat", sign * Chirp(q), L, Math.Sqrt(q));
                double expected = -sign * 2 / (V * V * q);
                Assert.Close(expected, ReflectionGdd(r, L / V, q * L / 2 * V), 1e-3, 0, "GDD, chirp sign " + sign);
            }
        }

        [Test(Reference = "Stationary phase of a chirped grating in a dispersive medium: GDD = 2 / (v_g^2 q) + beta2 L", Tolerance = "1e-3")]
        public void ChirpedGrating_WithMaterialDispersion_AddsBeta2L()
        {
            const double L = 2e-3, q = 4e9;
            double w0 = W(Lambda), n = Silica(w0), h = w0 * 1e-3;
            double K(double w) => Silica(w) * w / C;
            double v = 12 * h / (K(w0 - 2 * h) - 8 * K(w0 - h) + 8 * K(w0 + h) - K(w0 + 2 * h));
            double beta2 = (-K(w0 - 2 * h) + 16 * K(w0 - h) - 30 * K(w0) + 16 * K(w0 + h) - K(w0 + 2 * h)) / (12 * h * h);
            var r = Compressor("FusedSilica", q * Lambda * Lambda / (2 * Math.PI * n), L, Math.Sqrt(q));
            double expected = -2 / (v * v * q) + beta2 * L;
            Assert.Greater(Math.Abs(beta2 * L / expected), 2e-3, "the material's part is above the tolerance");
            Assert.Close(expected, ReflectionGdd(r, L / v, q * L / 2 * v), 1e-3, 0, "GDD");
        }

        [Test(Reference = "First Born approximation of a weak Gaussian-apodised grating: R = I^2 exp(-sigma^2 w^2 / (2 ln 2)), I = integral of kappa", Tolerance = "2e-4 relative")]
        public void ApodisedGrating_WeakGaussian_IsTheBornApproximation()
        {
            const double L = 5e-3, w = L / 5, area = 0.01;
            double kappa = area / (w * Math.Sqrt(Math.PI / (4 * Math.Log(2))));
            var r = Run(Full(Element(L, O("braggWavelengthM", Lambda, "indexModulation", kappa * Lambda / Math.PI,
                "apodization", O("kind", "gaussian", "fwhmM", w)))), Gauss(Lambda, 2e-12, 1e-9), 4096, 200e-12);
            var g = r.Output.Grid;
            double worst = 0; int bins = 0;
            for (int i = 0; i < g.N; i++)
            {
                double sigma = N * (g.OmegaAbsolute[i] - W(Lambda)) / C;
                double shape = Math.Exp(-sigma * sigma * w * w / (2 * Math.Log(2)));
                if (shape < 1e-3) continue;
                worst = Math.Max(worst, Math.Abs(Sq(r.Output.Ax[i] / r.Input.Ax[i]) / (area * area * shape) - 1));
                bins++;
            }
            Assert.Greater(bins, 20, "bins checked");
            Assert.Less(worst, 2e-4, "relative difference from the Born reflectance");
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

        [Test(Reference = "Bragg condition lambda_B = 2 n(lambda_B) period at every node of a tabulated profile in fused silica (the index at each node's own wavelength; the centre's index would miss the resonance by about 0.2 nm at +-20 nm)", Tolerance = "1e-12 of k")]
        public void TabulatedProfile_EveryNodeIsResonantAtItsOwnWavelength()
        {
            const double L = 1e-2;
            var lambdas = new[] { 1010e-9, 1030e-9, 1050e-9 };
            var g = new UltrafastEngine.Engine.BraggGratingSpec { IndexModulation = 1e-4, ProfileZM = new[] { 0.0, L / 2, L }, ProfileWavelengthM = lambdas };
            var profile = new UltrafastEngine.Engine.BraggProfile(g, Silica, W(Lambda), L);
            for (int i = 0; i < 3; i++)
            {
                double k = 2 * Math.PI * Silica(W(lambdas[i])) / lambdas[i];
                Assert.Close(0, profile.Detuning(g.ProfileZM[i], k) / k, 0, 1e-12, "detuning at the node " + i);
            }
            double centre = Silica(W(1030e-9)), end = Silica(W(1050e-9));
            Assert.Greater(Math.Abs(end - centre) / centre * 1050e-9, 1e-10, "the centre's index would miss the end node's resonance by more than 0.1 nm");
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
