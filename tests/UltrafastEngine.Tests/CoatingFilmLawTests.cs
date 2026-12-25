// CoatingFilmLawTests.cs -- the optional film laws of a nonlinear coating (core Physics/CoatingFilmLaws.cs): Kerr saturation n4, delayed Raman,
// standalone K-photon absorption and the Keldysh rate of the carriers.
//
// n4 isotropic film tensor under Kleinman symmetry: d eps_ij = (c5 / 10) [(4 |E|^4 + 2 |E.E|^2) d_ij + 4 |E|^2 E_i* E_j]; circular light has 0.4 of
// the index change of linear light. Raman: the coefficients of the core vector Raman term. K-photon absorption of a travelling wave with uniform
// intensity and two photons: T(t) = 1 / (1 + q(t)) (Sutherland, Handbook of Nonlinear Optics), so for a Gaussian pulse and a flat-top beam the energy
// transmission is sum_{n >= 1} (-q0)^(n-1) / sqrt(n). Keldysh, Sov. Phys. JETP 20, 1307 (1965).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Engine;
using UltrafastEngine.Materials;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Pulses;
using UltrafastEngine.Serialization;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Coatings: film laws (n4, Raman, K-photon absorption, Keldysh)")]
    public class CoatingFilmLawTests
    {
        private const double Lam = 1030e-9, Area = 1e-8, Na = 1.5;
        private const double C = PhysicalConstants.SpeedOfLightMPerS;
        private static double Wc => 2 * Math.PI * C / Lam;
        private static Material M(double n, double k = 0) => FilmStack.Constant(n, k);

        private static FilmStack Matched(double thicknessM, double n = Na) => new FilmStack
        {
            Incident = M(n), Substrate = M(n), LayerNames = new List<string> { "H" },
            Layers = new List<FilmLayer> { new FilmLayer { Material = M(n), ThicknessM = thicknessM } }
        };

        private static FilmStack Mirror() => FilmStack.FromJson(CoatingTwoPolarisationTests.QwStack(), n => MaterialLibrary.BuiltIn(n), "stack");

        private static CoatingNonlinearSegment Segment(FilmStack s, double n2, bool transmission = false, double aoi = 0) => new CoatingNonlinearSegment
        {
            Stack = () => s, N2 = O("value", n2), AoiDeg = aoi, Transmission = transmission, SelfSteepening = false, Key = "film " + Guid.NewGuid(),
            Area = p => Tuple.Create(Area, "the test")
        };

        private static PulseField Run(CoatingNonlinearSegment seg, PulseField p, out Dictionary<string, double> values, out double absorbedJ)
        {
            values = new Dictionary<string, double>();
            var host = new CoreSegmentHost("m", null, values, new List<string>(), new List<string>());
            return seg.Run(p, host, null, 1, false, out absorbedJ);
        }

        private static PulseField Pulse(double fwhm, double peakW, double angleDeg = 0, double chi = 0, int n = 2048, double window = 4e-12)
        {
            var o = O("shape", "gaussian", "centerWavelengthM", Lam, "durationFwhmS", fwhm, "peakPowerW", peakW);
            o.Set("polarization", O("angleDeg", angleDeg, "ellipticity", Math.Tan(chi)));
            return Go(Sys(O("id", "d", "type", "delay", "delayS", 0.0)), Spec(o, O("grid", O("auto", false, "n", n, "windowS", window)))).Output;
        }

        private static double PeakIntensity(PulseField p) => p.TemporalAx().Zip(p.TemporalAy(), (a, b) => a.Magnitude * a.Magnitude + b.Magnitude * b.Magnitude).Max() / Area;

        /// <summary>The Jones segment of the segment's laws, with a tight stepper (the run's default tolerance leaves about 3e-8 of the field).</summary>
        private static PulseField RunTight(CoatingNonlinearSegment seg, PulseField p)
        {
            var s = seg.Stack(); var g = p.Grid;
            var w = CoatingNonlinearity.JonesWeights(s.Incident, s.Substrate, s.Layers, seg.Laws("test"), seg.ThetaRad, g.ReportOmega, g.OmegaAbsolute, seg.Transmission);
            var prob = new CoatingJonesKerrProblem(g, w, Area, ThinLayerSegment.KerrOnlyLengthM, seg.SelfSteepening, 1, false);
            var state = new Complex[prob.Length];
            Array.Copy(p.Ax, 0, state, 0, g.N); Array.Copy(p.Ay, 0, state, g.N, g.N);
            var o = Steppers.PropagateCpu(prob, state, new StepperSettings { Tolerance = 1e-12 }, new StepStatistics());
            var ax = new Complex[g.N]; var ay = new Complex[g.N];
            Array.Copy(o, 0, ax, 0, g.N); Array.Copy(o, g.N, ay, 0, g.N);
            return p.WithSpectrum(ax, ay);
        }

        // ------------------------------------------------------------------ n4

        [Test(Category = "coatings", Reference = "a layer matched to the incident medium in front of a perfect conductor, s light, a whole number of half waves: eta = w = 4 cos^2, so n4 Leff = 64 <cos^6> n4 L = 20 n4 L (the n2 analogue is 6 n2 L)", Tolerance = "1e-6 relative")]
        public void N4_OfALayerOnAPerfectConductor_IsTwentyN4L()
        {
            const double n4 = 1e-33, L = Lam;
            var w = CoatingNonlinearity.JonesWeights(M(1.0), M(1.0, 1e8), new[] { new FilmLayer { Material = M(1.0), ThicknessM = L } },
                new CoatingLaws { N2 = new[] { 0.0 }, N4 = new[] { n4 } }, 0, Wc, new[] { Wc });
            var self = w.FilmTerms.Single(t => t.Output == 0 && t.Input == 0 && t.M.Equals(new Monomial(2, 0, 2, 0)));
            Console.WriteLine($"    n4 Leff / (n4 L) = {self.Carrier.Real / (n4 * L):F9}");
            Assert.Close(20 * n4 * L, self.Carrier.Real, 1e-6, 0, "n4 Leff");
        }

        [Test(Category = "coatings", Reference = "a travelling wave in an index-matched layer at 45 deg (a face in transmission): A(t) exp(i (omega / c) (n2 I + n4 I^2) L / cos theta)", Tolerance = "1e-8 of the peak field")]
        public void N4_MatchedFace_PhaseIsN2IPlusN4I2OverTheSlantPath()
        {
            const double n2 = 1e-19, L = 10e-6;
            var p = Pulse(100e-15, 2e8);
            double i0 = PeakIntensity(p), n4 = -0.3 * n2 / i0, k = p.Grid.ReportOmega / C;
            var seg = Segment(Matched(L), n2, true, 45); seg.N4 = O("value", n4);
            var o = RunTight(seg, p);
            var a = p.TemporalAx(); var b = o.TemporalAx(); double d = 0, max = a.Max(z => z.Magnitude), phase = 0;
            for (int i = 0; i < a.Length; i++)
            {
                double I = a[i].Magnitude * a[i].Magnitude / Area, phi = k * (n2 * I + n4 * I * I) * L / Math.Cos(Math.PI / 4);
                phase = Math.Max(phase, Math.Abs(phi));
                d = Math.Max(d, (a[i] * Complex.FromPolarCoordinates(1, phi) - b[i]).Magnitude / max);
            }
            Console.WriteLine($"    peak phase {phase:F4} rad, difference {d:E2}");
            Assert.Greater(phase, 0.05, "a real phase");
            Assert.Less(d, 1e-8, "field");
        }

        [Test(Category = "coatings", Reference = "isotropic chi5 with Kleinman symmetry (derived from P = eps0 chi5 (E.E)^2 E): circular light has 0.4 of the n4 index change of linear light at the same power", Tolerance = "1e-10")]
        public void N4_CircularLight_HasTwoFifthsOfTheLinearPhase()
        {
            const double L = 10e-6;
            double Phase(double angle, double chi)
            {
                var p = Pulse(100e-15, 2e8, angle, chi);
                double i0 = PeakIntensity(p);
                var seg = Segment(Matched(L), 0, true); seg.N4 = O("value", 1e-20 / i0);
                var o = RunTight(seg, p);
                var a = p.TemporalAx(); var b = o.TemporalAx();
                int m = 0; for (int i = 1; i < a.Length; i++) if (a[i].Magnitude > a[m].Magnitude) m = i;
                return (b[m] / a[m]).Phase;
            }
            double lin = Phase(0, 0), circ = Phase(0, Math.PI / 4);
            Console.WriteLine($"    linear {lin:F6} rad, circular {circ:F6} rad, ratio {circ / lin:F12}");
            Assert.Greater(lin, 0.01, "a real phase");
            Assert.Close(0.4, circ / lin, 1e-10, 0, "ratio");
        }

        // ------------------------------------------------------------------ Raman

        private static JsonObject Silica() => O("H", O("kind", "silica", "fraction", 0.18));

        private static void EqualsTheCoreBulk(double angle, double chi, string what)
        {
            const double n2 = 2e-19, L = 10e-6;
            var p = Pulse(60e-15, 2e9, angle, chi);
            var seg = Segment(Matched(L), n2, true); seg.Raman = Silica(); seg.SelfSteepening = true;
            var o = Run(seg, p, out var values, out _);
            var med = new NonlinearMedium
            {
                N2 = n2, RamanFraction = 0.18, EnableRaman = true, EnableSelfSteepening = true,
                Raman = Models.ModelRegistry.CreateDefault().Create<Models.IDelayedResponse>("delayedResponse", Models.ModelSpec.FromJson(O("kind", "silica"), Models.ModelSource.SystemData, "test"))
            };
            var host = new CoreSegmentHost("m", null, new Dictionary<string, double>(), new List<string>(), new List<string>());
            var r = ThinLayerSegment.Run(p, med, Area, L, null, "m", host, "bulk", Stopwatch.StartNew(), 0);
            double max = Math.Max(r.Ax.Max(z => z.Magnitude), r.Ay.Max(z => z.Magnitude)), d = 0;
            for (int i = 0; i < r.Ax.Length; i++) d = Math.Max(d, Math.Max((o.Ax[i] - r.Ax[i]).Magnitude, (o.Ay[i] - r.Ay[i]).Magnitude) / max);
            var none = Segment(Matched(L), n2, true); none.SelfSteepening = true;
            var q = Run(none, p, out _, out _);
            double raman = o.Ax.Zip(q.Ax, (x, y) => (x - y).Magnitude).Max() / max;
            Console.WriteLine($"    {what}: difference from the core bulk {d:E2}; the Raman part moves the field by {raman:E2}; B {values["kerrBRad"]:F4}");
            Assert.Greater(raman, 1e-3, "Raman acts");
            Assert.Less(d, 1e-8, "field = core bulk (" + what + ")");
        }

        [Test(Category = "coatings", Reference = "a core medium with n2 L and the same silica Raman response (one polarisation)", Tolerance = "1e-8 of the peak field")]
        public void Raman_OnePolarisation_EqualsACoreBulk() => EqualsTheCoreBulk(0, 0, "x");

        [Test(Category = "coatings", Reference = "the core vector Raman term (Hellwarth; Lin and Agrawal) of a medium with n2 L, elliptical light at normal incidence", Tolerance = "1e-8 of the peak field")]
        public void Raman_TwoPolarisations_EqualsTheCoreVectorRaman() => EqualsTheCoreBulk(30, 0.3, "elliptical");

        [Test(Category = "coatings", Reference = "the Hermitian form with a dispersive weight (a quarter-wave mirror at 30 deg, s and p, Raman and n4 in the H layers): photon number sum |A|^2 / omega conserved with self-steepening", Tolerance = "1e-12 relative")]
        public void Raman_ObliqueWithSelfSteepening_ConservesThePhotonNumber()
        {
            var st = Mirror(); var n2 = CoatingNonlinearSegment.LayerN2(st, O("H", 7e-19, "L", 2.5e-20), out _);
            var p = Pulse(60e-15, 2e8, 45, 0.2);
            var g = p.Grid; var seg = Segment(st, 0, false, 30);
            seg.N2 = O("H", 7e-19, "L", 2.5e-20); seg.Raman = Silica(); seg.N4 = O("H", -1e-34);
            var w = CoatingNonlinearity.JonesWeights(st.Incident, st.Substrate, st.Layers, seg.Laws("test"), Math.PI / 6, g.ReportOmega, g.OmegaAbsolute);
            var prob = new CoatingJonesKerrProblem(g, w, Area, ThinLayerSegment.KerrOnlyLengthM, true, 1, false);
            var state = new Complex[prob.Length];
            Array.Copy(p.Ax, 0, state, 0, g.N); Array.Copy(p.Ay, 0, state, g.N, g.N);
            var o = Steppers.PropagateCpu(prob, state, new StepperSettings { Tolerance = 1e-12 }, new StepStatistics());
            double Photons(Complex[] s) { double x = 0; for (int i = 0; i < s.Length; i++) { double om = g.OmegaAbsolute[i % g.N]; if (om > 0) x += s[i].Magnitude * s[i].Magnitude / om; } return x; }
            double change = Photons(o) / Photons(state) - 1, moved = o.Zip(state, (a, b) => (a - b).Magnitude).Max() / state.Max(z => z.Magnitude);
            Console.WriteLine($"    photon number change {change:E2}; field moves by {moved:E2}");
            Assert.Greater(moved, 1e-2, "a real nonlinearity");
            Assert.Less(Math.Abs(change), 1e-12, "photon number");
        }

        [Test(Category = "coatings", Reference = "the response integrates to 1: for a 1 ps pulse (silica, 30 fs decay) the B-integral equals the instantaneous one", Tolerance = "1e-3 relative")]
        public void Raman_LongPulse_HasTheInstantaneousB()
        {
            var p = Pulse(1e-12, 1e9, 0, 0, 4096, 12e-12);
            var seg = Segment(Matched(10e-6), 2e-19, true); Run(seg, p, out var a, out _);
            var r = Segment(Matched(10e-6), 2e-19, true); r.Raman = Silica(); Run(r, p, out var b, out _);
            Console.WriteLine($"    B instantaneous {a["kerrBRad"]:F6}, with Raman {b["kerrBRad"]:F6}");
            Assert.Close(a["kerrBRad"], b["kerrBRad"], 1e-3, 0, "B");
        }

        // ------------------------------------------------------------------ K-photon absorption

        private static JsonObject TwoPhoton(double beta, string model = null)
        {
            var o = O("material", "H", "order", 2, "betaK", beta);
            if (model != null) o.Set("model", model);
            return o;
        }

        [Test(Category = "coatings", Reference = "two-photon absorption of a travelling wave, flat-top beam, Gaussian pulse (Sutherland, Handbook of Nonlinear Optics): T(t) = 1 / (1 + q(t)), energy transmission sum_{n>=1} (-q0)^(n-1) / sqrt(n), q0 = beta I0 L / cos theta = 1e-3, a face at 45 deg", Tolerance = "1e-6")]
        public void TwoPhoton_MatchedFace_TransmitsTheSeries()
        {
            const double L = 10e-6, q0 = 1e-3;
            var p = Pulse(100e-15, 1e8);
            double i0 = PeakIntensity(p), beta = q0 * Math.Cos(Math.PI / 4) / (i0 * L);
            var seg = Segment(Matched(L), 0, true, 45); seg.MultiphotonAbsorption = TwoPhoton(beta);
            var o = Run(seg, p, out _, out _);
            double t = o.TotalEnergyJ() / p.TotalEnergyJ(), expected = Enumerable.Range(1, 8).Sum(n => Math.Pow(-q0, n - 1) / Math.Sqrt(n));
            Console.WriteLine($"    T {t:F10}, series {expected:F10}");
            Assert.Close(expected, t, 1e-6, 0, "energy transmission");
        }

        [Test(Category = "coatings", Reference = "a layer matched to the incident medium on a perfect conductor, two photons: eta = 4 cos^2, so the absorbed fraction is 16 <cos^4> = 6 times beta I L, times 1 / sqrt 2 for a Gaussian pulse", Tolerance = "Level 1 1e-6, Level 1.5 1e-3")]
        public void TwoPhoton_OnAPerfectConductor_AbsorbsSixBetaIL()
        {
            const double L = Lam;
            // a long pulse: the reference takes the standing wave of the carrier, and Level 1.5 resolves the round trip in the layer (7 fs)
            var p = Pulse(1e-12, 1e8, 0, 0, 4096, 12e-12);
            double i0 = PeakIntensity(p), beta = 1e-7 / (i0 * L), expected = 6 * beta * i0 * L / Math.Sqrt(2);
            var st = new FilmStack
            {
                Incident = M(1.0), Substrate = M(1.0, 1e8), LayerNames = new List<string> { "H" },
                Layers = new List<FilmLayer> { new FilmLayer { Material = M(1.0), ThicknessM = L } }
            };
            var one = Segment(st, 0); one.MultiphotonAbsorption = TwoPhoton(beta, "level1");
            var o1 = Run(one, p, out _, out _);
            double f1 = 1 - o1.TotalEnergyJ() / p.TotalEnergyJ();
            var half = Segment(st, 0); half.MultiphotonAbsorption = TwoPhoton(beta);
            Run(half, p, out _, out double absorbed);
            double f15 = absorbed / p.TotalEnergyJ();
            Console.WriteLine($"    absorbed / (6 beta I L / sqrt 2): Level 1 {f1 / expected:F8}, Level 1.5 {f15 / expected:F6}");
            Assert.Close(expected, f1, 1e-6, 0, "Level 1");
            Assert.Close(expected, f15, 1e-3, 0, "Level 1.5");
        }

        // ------------------------------------------------------------------ Keldysh

        [Test(Category = "coatings", Reference = "Keldysh 1965, the multiphoton limit (gamma = 20): d ln W / d ln I = K = floor(Ug / hbar omega) + 1", Tolerance = "1e-2")]
        public void Keldysh_MultiphotonLimit_HasSlopeK()
        {
            const double gap = 3.9, mass = 0.5, n = 2.1, q = 1.602176634e-19, me = 9.1093837015e-31, eps0 = 8.8541878128e-12;
            double w = Wc, field = w * Math.Sqrt(mass * me * gap * q) / (q * 20), I = n * C * eps0 * field * field / 2;
            var rate = new KeldyshRate(gap, mass, w, 2e28, n);
            double slope = Math.Log(rate.Rate(I * 1.001) / rate.Rate(I / 1.001)) / (2 * Math.Log(1.001));
            int K = (int)Math.Floor(gap / (1.0545718176461565e-34 * w / q)) + 1;
            Console.WriteLine($"    slope {slope:F5}, K = {K}");
            Assert.Close(K, slope, 0, 1e-2, "slope");
        }

        private static JsonObject KeldyshCarriers(string model = null)
        {
            var c = O("material", "H", "order", 4, "rate", "keldysh", "bandGapEv", 3.9, "neutralDensityM3", 2e28, "effectiveMass", 0.5, "absorption", false);
            if (model != null) c.Set("model", model);
            return c;
        }

        [Test(Category = "coatings", Reference = "Level 1.5 in the instantaneous-field limit: the density of each depth is rho_n int W_Keldysh(eta_j I(t)) dt with the core rate, averaged over the depths of the H layers", Tolerance = "1e-6 relative")]
        public void Keldysh_InstantaneousFields_DensityIsTheDepthQuadratureOfTheCoreRate()
        {
            var st = Mirror(); var p = Pulse(100e-15, 2e7);
            var seg = Segment(st, 0); seg.Carriers = KeldyshCarriers(); seg.InstantaneousFields = true;
            Run(seg, p, out var values, out _);
            var g = p.Grid; var a = p.TemporalAx(); double wc = g.ReportOmega;
            var used = st.LayerNames.Select(x => x == "H").ToArray();
            var f = CoatingDepthFields.Solve(st.Incident, st.Substrate, st.Layers, 0, false, wc, g.OmegaAbsolute, used, 2, g.N / 2 - 1, g.N / 2 + 1);
            double num = 0;
            for (int j = 0; j < f.Samples; j++)
            {
                double n = f.LayerIndex[j], eta = n / f.N0 * f.CarrierX[j].Magnitude * f.CarrierX[j].Magnitude;
                var rate = new KeldyshRate(3.9, 0.5, wc, 2e28, n);
                var w = a.Select(z => rate.Rate(eta * z.Magnitude * z.Magnitude / Area)).ToArray();
                double sum = 0; for (int i = 1; i < w.Length; i++) sum += 0.5 * g.DTime * (w[i] + w[i - 1]);
                num += f.WeightM[j] * 2e28 * sum;
            }
            double expected = num / f.ThicknessM;
            Console.WriteLine($"    density {values["peakCarrierDensityM3"]:E8}, quadrature {expected:E8} (rho / rho_n {expected / 2e28:E2})");
            Assert.Less(expected / 2e28, 1e-6, "below depletion");
            Assert.Close(expected, values["peakCarrierDensityM3"], 1e-6, 0, "density");
        }

        [Test(Category = "coatings", Reference = "contract: the Keldysh rate needs Level 1.5 (Level 1 counts carriers with int eta^K dz)", Tolerance = "message text")]
        public void Keldysh_AtLevelOne_IsRefused()
        {
            var seg = Segment(Mirror(), 0); seg.Carriers = KeldyshCarriers("level1");
            var p = Pulse(100e-15, 1e8); string msg = null;
            try { Run(seg, p, out _, out _); } catch (JsonException ex) { msg = ex.Message; }
            Assert.True(msg != null && msg.Contains("carriers.rate \"keldysh\" needs carriers.model \"level1.5\""), "message: " + msg);
        }

        // ------------------------------------------------------------------ through a system

        [Test(Category = "coatings", Reference = "contract: a core mirror takes n4M4PerW2, raman and multiphotonAbsorption by layer name and runs them (its output differs from the plain Kerr mirror's)", Tolerance = "1e-6 of the field")]
        public void CoreMirror_TakesTheFilmLaws()
        {
            var layers = CoatingTwoPolarisationTests.QwStack().GetArray("layers");
            var nl = O("n2M2PerW", O("H", 7e-19), "areaM2", Area);
            var full = O("n2M2PerW", O("H", 7e-19), "areaM2", Area, "n4M4PerW2", O("H", -1e-33), "raman", Silica(), "multiphotonAbsorption", TwoPhoton(1e-11));
            Pulses.PulseField Out(JsonObject nonlinear) => Go(
                Sys(O("id", "M1", "type", "mirror", "coating", O("kind", "stack", "designWavelengthM", Lam, "layers", layers, "nonlinear", nonlinear))),
                Spec(O("shape", "gaussian", "centerWavelengthM", Lam, "durationFwhmS", 60e-15, "peakPowerW", 2e7))).Output;
            var a = Out(nl); var b = Out(full);
            double max = a.Ax.Max(z => z.Magnitude), d = a.Ax.Zip(b.Ax, (x, y) => (x - y).Magnitude).Max() / max;
            Console.WriteLine($"    difference {d:E2}");
            Assert.Greater(d, 1e-6, "the laws act");
        }
    }
}
