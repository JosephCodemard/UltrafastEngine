// CoatingFdtdFilmTests.cs -- Level 3 with dispersive layers, the carrier laws, K-photon absorption, n4, Raman and chi2
// (plugins/coatings/src/LorentzFit.cs, Fdtd1DVector.Film.cs).
// References: the transfer matrix of the fitted and of the catalogue dispersion; closed forms of the rate equation; a travelling wave in an index-matched
// layer (Kerr and n4 phase, two-photon transmission, undepleted second-harmonic generation); a core bulk medium with the same n2 L and Raman response.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Numerics;
using UltrafastEngine.Plugins.Coatings;
using UltrafastEngine.Results;
using UltrafastEngine.Engine;
using UltrafastEngine.Materials;
using UltrafastEngine.Pulses;
using UltrafastEngine.Serialization;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Coatings: film laws and dispersion in the FDTD (Level 3)")]
    public class CoatingFdtdFilmTests
    {
        private const double Lam = 1030e-9, Na = 1.45, L = 3e-6;
        private const double C = PhysicalConstants.SpeedOfLightMPerS;
        private static readonly double Wc = 2 * Math.PI * C / Lam;
        private static double Eps0 => PlasmaResponse.RateConstants.Eps0FPerM;

        private static JsonObject With(JsonObject r, params object[] extra)
        {
            for (int i = 0; i < extra.Length; i += 2) foreach (var kv in O((string)extra[i], extra[i + 1])) r.Set(kv.Key, kv.Value);
            return r;
        }

        private static NonlinearProblem Problem(JsonObject req) => NonlinearProblem.FromJson(req, true);

        /// <summary>An index-matched layer "H" of 3 um in media of the same index: one travelling wave.</summary>
        private static JsonObject Matched(double fwhmFs, double intensity, double n2 = 0, int ppw = 96) => O("stack",
            O("incident", O("n", Na), "substrate", O("n", Na), "layers", A(O("n", Na, "name", "H", "thicknessM", L))), "wavelengthM", Lam,
            "n2M2PerW", O("H", n2), "pulse", O("shape", "gaussian", "durationFwhmFs", fwhmFs, "peakIntensityWM2", intensity), "pointsPerWavelength", ppw);

        private static double Energy(Complex[] a) => a.Sum(z => z.Magnitude * z.Magnitude);
        private static double TransmittedB(NonlinearOutput o) => NonlinearProblem.BAtPeak(o.Transmitted, o.TransmittedReference);

        // ------------------------------------------------------------------ dispersive layers

        private static JsonObject CatalogueStack(double[] thickness = null)
        {
            var layers = new JsonArray(Enumerable.Range(0, 7).Select(i =>
            {
                var l = O("material", i % 2 == 0 ? "Ta2O5_film" : "SiO2_film", "name", i % 2 == 0 ? "H" : "L");
                if (thickness == null) l.Set("qwot", 1.0); else l.Set("thicknessM", thickness[i]);
                return (JsonValue)l;
            }).ToArray());
            return O("incident", O("n", 1.0), "substrate", O("n", 1.45), "designWavelengthM", Lam, "layers", layers);
        }

        [Test(Category = "coatings", Reference = "a 7-layer Ta2O5 / SiO2 stack with the catalogue dispersion, 0 and 45 deg: the FDTD of the 2-pole Lorentz fit against the transfer matrix of the fit at second order (unchanged Courant numbers), and the fit against the catalogue index", Tolerance = "fit 1e-4 in n; error ratio 4 +- 0.4 from 96 to 192 cells per wavelength; FDTD at 192 against the catalogue transfer matrix 1e-3")]
        public void DispersiveLayers_ConvergeToTheFittedTransferMatrix_AtSecondOrder()
        {
            JsonObject Request(JsonObject stack, int ppw, double aoi, string pol) => With(CoatingValidationTests.Req(stack, 30, 1e9, ppw),
                "dispersive", true, "aoiDeg", aoi, "pol", pol);
            var catalogue = Stack.FromJson(CatalogueStack());
            var ratios = new List<(string, double)>();
            foreach (var (aoi, pol) in new[] { (0.0, "s"), (45.0, "s"), (45.0, "p") })
            {
                var pr0 = Problem(Request(CatalogueStack(), 96, aoi, pol));
                double xi = Math.Sin(aoi * Math.PI / 180);
                var sized = catalogue.Layers.Select((l, i) =>
                {
                    double q = Math.Sqrt(pr0.LayerFits[i].EpsInf - xi * xi), cell = Lam / 96 / q, m = Math.Floor(0.95 * l.ThicknessM / cell);
                    return (m + 0.001) / 0.95 * cell;
                }).ToArray();
                var errs = new List<double>(); double toCatalogue = 0, fit = 0;
                foreach (int ppw in new[] { 96, 192 })
                {
                    var pr = Problem(Request(CatalogueStack(sized), ppw, aoi, pol));
                    var (w, rf, rt, err, run) = Fdtd1DVector.LinearCheck(pr);
                    errs.Add(err); fit = run.Values["dispersionFitError"];
                    var cat = Stack.FromJson(CatalogueStack(sized));
                    toCatalogue = w.Select((x, k) =>
                    {
                        var r = ThinFilm.Evaluate(x, aoi * Math.PI / 180, ThinFilm.ComplexIndex(cat.Incident, x), ThinFilm.ComplexIndex(cat.Substrate, x), cat.Layers);
                        return (rf[k] - (pol == "p" ? r.Rp : r.Rs)).Magnitude;
                    }).Max();
                    Assert.Less(Math.Abs(run.Values["energyBalance"]), 1e-6, "energy");
                }
                Console.WriteLine($"    {aoi} deg {pol}: fit {fit:E2}, error {errs[0]:E2} -> {errs[1]:E2} (ratio {errs[0] / errs[1]:F3}), against the catalogue {toCatalogue:E2}; eps_inf H {pr0.LayerFits[0].EpsInf:F3}, L {pr0.LayerFits[1].EpsInf:F3}");
                Assert.Less(fit, 1e-4, "fit");
                Assert.Less(toCatalogue, 1e-3, "catalogue");
                ratios.Add((aoi + " " + pol, errs[0] / errs[1]));
            }
            foreach (var (what, ratio) in ratios) Assert.Close(4, ratio, 0, 0.4, what + ": error ratio");
        }

        [Test(Category = "coatings", Reference = "an absorbing layer (k = 3e-4) as a damped Lorentz fit, at 45 deg: absorbed + reflected + transmitted = incident, and the transfer matrix of the fit", Tolerance = "budget 1e-5; r 1e-3; absorbed within 2 % of 1 - R - T of the continuous-wave transfer matrix at the carrier")]
        public void DispersiveAbsorbingLayer_AbsorbsAndCloses()
        {
            var st = O("incident", O("n", 1.0), "substrate", O("n", 1.45), "layers", A(O("n", 2.1, "k", 3e-4, "name", "H", "thicknessM", 2e-6)));
            var pr = Problem(With(CoatingValidationTests.Req(st, 200, 1e9, 192), "dispersive", true, "aoiDeg", 45.0, "pol", "p"));
            var (w, rf, rt, err, run) = Fdtd1DVector.LinearCheck(pr);
            var sol = ThinFilm.Evaluate(Wc, Math.PI / 4, 1, 1.45, pr.Stack.Layers);
            double want = 1 - sol.Rp.Magnitude * sol.Rp.Magnitude - sol.Tp.Magnitude * sol.Tp.Magnitude, got = run.AbsorbedFraction;
            Console.WriteLine($"    fit {run.Values["dispersionFitError"]:E2}, r error {err:E2}, absorbed {got:E4}, transfer matrix {want:E4}, balance {run.Values["energyBalance"]:E1}");
            Assert.Less(err, 1e-3, "r");
            Assert.Less(Math.Abs(run.Values["energyBalance"]), 1e-5, "budget");
            Assert.Close(want, got, 0.02, 0, "absorbed");
        }

        // ------------------------------------------------------------------ carriers and multiphoton absorption

        [Test(Category = "coatings", Reference = "closed forms of the rate equation at constant local intensity, stepped as an FDTD node steps it: depletion only rho = rho_n (1 - exp(-W t)); avalanche and recombination without depletion rho = (G / lambda)(exp(lambda t) - 1), G = W rho_n, lambda = sigma_av I / U - 1 / tau_r", Tolerance = "1e-4 relative")]
        public void CarrierNode_HasTheClosedForms()
        {
            foreach (bool depletion in new[] { true, false })
            {
                var car = O("material", "H", "order", 3, "sigmaK", 2e-38, "neutralDensityM3", 2e28, "effectiveMass", 0.5, "depletion", depletion,
                    "avalanche", !depletion, "collisionTimeS", 1e-15);
                if (!depletion) car.Set("recombinationS", 150e-15);
                var cs = Problem(With(CoatingValidationTests.Req(CoatingValidationTests.QwStack(2), 100, 1e16), "carriers", car)).Carriers;
                double i = depletion ? 6e16 : 5e15, t = 200e-15, dt = t / 20000, rho = 0;
                for (int n = 0; n < 20000; n++) rho = cs.NodeStep(0, rho, i, dt).rho;
                double w = cs.LayerRate[0].Rate(i), want;
                if (depletion) want = 2e28 * (1 - Math.Exp(-w * t));
                else
                {
                    double lambda = cs.AvalanchePerJ[0] * i - 1 / 150e-15;
                    want = w * 2e28 / lambda * (Math.Exp(lambda * t) - 1);
                }
                Console.WriteLine($"    depletion {depletion}: rho {rho:E8}, closed form {want:E8}");
                Assert.Close(want, rho, 1e-4, 0, "density");
            }
        }

        [Test(Category = "coatings", Reference = "one-photon-order ionisation with strong depletion in an index-matched layer (a density so small that the field is unchanged): rho = rho_n (1 - exp(-sigma_1 int I dt)), on both lattices", Tolerance = "1e-4 relative")]
        public void Depletion_InAMatchedLayer_FollowsTheClosedForm()
        {
            const double I = 1e14, tau = 100e-15, rhoN = 1e18;
            double integral = I * tau * Math.Sqrt(Math.PI / (4 * Math.Log(2))), sigma = Math.Log(2) / integral;
            var car = O("material", "H", "order", 1, "sigmaK", sigma, "neutralDensityM3", rhoN);
            var req = With(Matched(100, I), "carriers", car);
            double want = rhoN * (1 - Math.Exp(-sigma * integral));
            foreach (var (what, o) in new[] { ("one component", Fdtd1D.Run(Problem(req), kerr: false)), ("vector", Fdtd1DVector.Run(Problem(req), kerr: false)) })
            {
                double rho = o.Values["peakCarrierDensityM3"];
                Console.WriteLine($"    {what}: rho / rho_n {rho / rhoN:F7}, closed form {want / rhoN:F7}");
                Assert.Close(want, rho, 1e-4, 0, what);
            }
        }

        [Test(Category = "coatings", Reference = "two-photon absorption of a Gaussian pulse in a matched layer: (flat-top beam: a plane wave) T = sum (-q0)^(n-1) / sqrt(n), q0 = beta I0 L / cos theta (Sutherland, Handbook of Nonlinear Optics), 0 and 45 deg", Tolerance = "1e-2 of the absorbed fraction 1 - T")]
        public void TwoPhotonAbsorption_MatchedLayer_HasTheGaussianPulseTransmission()
        {
            const double I = 1e15, q0 = 0.05;
            foreach (double aoi in new[] { 0.0, 45.0 })
            {
                double beta = q0 * Math.Cos(aoi * Math.PI / 180) / (I * L), t = 0;
                for (int n = 1; n < 30; n++) t += Math.Pow(-q0, n - 1) / Math.Sqrt(n);
                var o = Fdtd1DVector.Run(Problem(With(Matched(100, I), "aoiDeg", aoi, "multiphotonAbsorption", O("material", "H", "order", 2, "betaK", beta), "pointsPerWavelength", 192)));
                double got = 1 - Energy(o.Transmitted) / Energy(o.TransmittedReference);
                Console.WriteLine($"    {aoi} deg: absorbed {got:E5}, closed form {1 - t:E5}; balance {o.Values["energyBalance"]:E1}");
                Assert.Close(1 - t, got, 1e-2, 0, "absorbed");
                Assert.Less(Math.Abs(o.Values["energyBalance"]), 1e-5, "energy");
            }
        }

        // ------------------------------------------------------------------ n4 and Raman

        [Test(Category = "coatings", Reference = "a travelling wave in an index-matched layer: B = (omega / c)(n2 I + n4 I^2) L / cos theta, 0 and 45 deg; circular light has 0.4 of the linear n4 phase (isotropic chi5, Kleinman symmetry)", Tolerance = "2e-3 relative; 1e-2 on the ratio")]
        public void N4_MatchedLayer_HasTheSlantPathPhase()
        {
            const double I = 3e14, n2 = 7e-19, n4 = 1.4e-33;
            foreach (var (aoi, pol) in new[] { (0.0, "s"), (45.0, "s"), (45.0, "p") })
            {
                var o = Fdtd1DVector.Run(Problem(With(Matched(100, I, n2), "aoiDeg", aoi, "pol", pol, "n4M4PerW2", O("H", n4))));
                double want = Wc / C * (n2 * I + n4 * I * I) * L / Math.Cos(aoi * Math.PI / 180), b = TransmittedB(o);
                Console.WriteLine($"    {aoi} deg {pol}: B {b:E5}, expected {want:E5}");
                Assert.Close(want, b, 2e-3, 0, "B");
            }
            double s = 1 / Math.Sqrt(2);
            var circ = Fdtd1DVector.Run(Problem(With(Matched(100, I), "polarization", O("s", new[] { s, 0.0 }, "p", new[] { 0.0, s }), "n4M4PerW2", O("H", n4))));
            var lin = Fdtd1DVector.Run(Problem(With(Matched(100, I), "n4M4PerW2", O("H", n4))));
            var c = circ.TransmittedReference.Zip(circ.Transmitted, (a, b) => a.Magnitude > 0 ? b / a : 1).ToArray();
            int j = 0; for (int k = 1; k < circ.TransmittedReference.Length; k++) if (circ.TransmittedReference[k].Magnitude > circ.TransmittedReference[j].Magnitude) j = k;
            double ratio = c[j].Phase / TransmittedB(lin);
            Console.WriteLine($"    circular / linear {ratio:F5}");
            Assert.Close(0.4, ratio, 1e-2, 0, "0.4");
        }

        private static JsonObject Silica => O("H", O("kind", "silica", "fraction", 0.18));

        [Test(Category = "coatings", Reference = "the delayed response has unit integral: a 1 ps pulse has the B of the instantaneous Kerr response", Tolerance = "1e-2 relative")]
        public void Raman_LongPulse_HasTheInstantaneousB()
        {
            const double I = 3e15, n2 = 7e-19;
            var plain = Fdtd1DVector.Run(Problem(Matched(1000, I, n2, 48)));
            var delayed = Fdtd1DVector.Run(Problem(With(Matched(1000, I, n2, 48), "raman", Silica)));
            double a = TransmittedB(plain), b = TransmittedB(delayed);
            Console.WriteLine($"    B instantaneous {a:E5}, with Raman {b:E5}; balance {delayed.Values["energyBalance"]:E1}; {plain.Seconds:F1} + {delayed.Seconds:F1} s");
            Assert.Close(a, b, 1e-2, 0, "B");
        }

        [Test(Category = "coatings", Reference = "a core bulk medium with the same n2 L and silica Raman response: the spectral centroid shift of a 30 fs pulse", Tolerance = "5 % of the shift")]
        public void Raman_ShortPulse_HasTheCentroidShiftOfACoreBulk()
        {
            const double I = 3e15, n2 = 7e-19, area = 1e-9;
            var pr = Problem(With(Matched(30, I, n2), "raman", Silica, "grid", O("windowFs", 600.0)));
            var o = Fdtd1DVector.Run(pr);
            double fdtd = pr.Centroid(o.Transmitted) - pr.Centroid(o.TransmittedReference);
            var pulse = O("shape", "gaussian", "centerWavelengthM", Lam, "durationFwhmS", 30e-15, "peakPowerW", I * area);
            var p = Go(Sys(O("id", "d", "type", "delay", "delayS", 0.0)), Spec(pulse, O("grid", O("auto", false, "n", 2048, "windowS", 2e-12)))).Output;
            var med = new NonlinearMedium
            {
                N2 = n2, RamanFraction = 0.18, EnableRaman = true, EnableSelfSteepening = true,
                Raman = Models.ModelRegistry.CreateDefault().Create<Models.IDelayedResponse>("delayedResponse", Models.ModelSpec.FromJson(O("kind", "silica"), Models.ModelSource.SystemData, "test"))
            };
            var host = new CoreSegmentHost("m", null, new Dictionary<string, double>(), new List<string>(), new List<string>());
            var r = ThinLayerSegment.Run(p, med, area, L, null, "m", host, "bulk", Stopwatch.StartNew(), 0);
            double core = PulseMetrics.Moments(r.Grid.OmegaAbsolute, r.SpectralIntensity()).Item1 - PulseMetrics.Moments(p.Grid.OmegaAbsolute, p.SpectralIntensity()).Item1;
            Console.WriteLine($"    centroid shift: FDTD {fdtd:E4} rad/s, core {core:E4} rad/s, B {TransmittedB(o):E3}");
            Assert.Less(core, -1e9, "a red shift");
            Assert.Close(core, fdtd, 0.05, 0, "centroid shift");
        }

        // ------------------------------------------------------------------ chi2

        private static JsonObject Chi2Layer(double zzz, double zxx, double xzx) =>
            O("layers", O("H", O("symmetry", "cinfv", "zzzMPerV", zzz, "zxxMPerV", zxx, "xzxMPerV", xzx)));

        [Test(Category = "coatings", Reference = "C-infinity-v about the normal: no second harmonic at normal incidence", Tolerance = "below 1e-12 of the incident energy")]
        public void Chi2_AtNormalIncidence_MakesNoSecondHarmonic()
        {
            var o = Fdtd1DVector.Run(Problem(With(Matched(100, 1e15), "chi2", Chi2Layer(2e-12, 1e-12, 1e-12))), kerr: false);
            Console.WriteLine($"    reflected {o.Values["shReflectedFraction"]:E2}, transmitted {o.Values["shTransmittedFraction"]:E2}");
            Assert.Less(o.Values["shReflectedFraction"] + o.Values["shTransmittedFraction"], 1e-12, "SH");
        }

        [Test(Category = "coatings", Reference = "undepleted, phase-matched second-harmonic generation in an index-matched layer at 45 deg (Boyd, Nonlinear Optics, sec. 2.2): |A_2| = omega chi_eff |A|^2 L / (2 n c cos theta) in real field amplitudes, chi_eff = sin theta (chi_zxx + 2 chi_xzx cos^2 theta + ... ) for p in, sin theta chi_zxx for s in; both give p light only", Tolerance = "2e-2 relative")]
        public void Chi2_MatchedLayerAt45Degrees_HasTheUndepletedAmplitude()
        {
            const double I = 1e15, zzz = 0.7e-12, zxx = 1.3e-12, xzx = 0.9e-12;
            double s = Math.Sin(Math.PI / 4), c = s, e1 = Math.Sqrt(2 * I / (Na * Eps0 * C));
            foreach (var pol in new[] { "p", "s" })
            {
                var pr = Problem(With(Matched(100, I), "aoiDeg", 45.0, "pol", pol, "chi2", Chi2Layer(zzz, zxx, xzx)));
                var o = Fdtd1DVector.Run(pr, kerr: false);
                // E = e1 (cos theta, 0, -sin theta) for p, e1 y for s; the harmonic's p unit vector is (cos theta, 0, -sin theta)
                double eff = pol == "p" ? s * (2 * xzx * c * c + zxx * c * c + zzz * s * s) : s * zxx;
                double want = Wc * eff * e1 * e1 * L / (2 * Na * C * c);
                int j = 0; for (int k = 1; k < o.ShTransmittedP.Length; k++) if (o.ShTransmittedP[k].Magnitude > o.ShTransmittedP[j].Magnitude) j = k;
                double got = o.ShTransmittedP[j].Magnitude * Math.Sqrt(2 / (Na * Eps0 * C)), sPart = o.ShTransmittedS.Max(z => z.Magnitude) / o.ShTransmittedP[j].Magnitude;
                Console.WriteLine($"    {pol} in: |E_2| {got:E5} V/m, expected {want:E5}; s part {sPart:E2}; balance {o.Values["energyBalance"]:E1}");
                Assert.Close(want, got, 2e-2, 0, pol + " in");
                Assert.Less(sPart, 1e-10, "p only");
            }
        }

        [Test(Category = "coatings", Reference = "the refusals: an amorphous film without a stated symmetry, a Raman kind without an auxiliary equation, chi2 at Level 2", Tolerance = "messages")]
        public void RefusedInputs_SayWhy()
        {
            string Refusal(JsonObject req) { try { Commands.Execute(req); return ""; } catch (JsonException e) { return e.Message; } }
            var m = Refusal(With(Matched(100, 1e14), "command", "coatings.fdtd", "chi2", O("layers", O("H", O("zzzMPerV", 1e-12)))));
            Assert.True(m.Contains("centrosymmetric"), m);
            m = Refusal(With(Matched(100, 1e14, 7e-19), "command", "coatings.fdtd", "raman", O("H", O("kind", "linAgrawal", "fraction", 0.245))));
            Assert.True(m.Contains("no time-domain ADE"), m);
            m = Refusal(With(Matched(100, 1e14), "command", "coatings.nonlinear_tmm", "chi2", Chi2Layer(1e-12, 0, 0)));
            Assert.True(m.Contains("Level 2 is an envelope model"), m);
        }
    }
}
