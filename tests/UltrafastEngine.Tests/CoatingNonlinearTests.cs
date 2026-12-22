// CoatingNonlinearTests.cs -- work package K8a: the Level 1 nonlinear coating (core Physics/ThinFilmFields.cs CoatingNonlinearity, fitting plugin
// `coating` operator, plugins/fitting/src/CoatingNonlinear.cs; docs/plugins/coatings.md#level-1-nonlinear-coating).
// References: (1) the Level 1 weight n2 Leff(omega) = sum n2 int eta(z, omega_c) w(z, omega) dz against a brute-force sliced transfer matrix (every layer cut
// into sublayers, each with dn = n2 I eta(z), the change of arg r by central differences) -- independent of the perturbation formula; (2) a layer
// matched to the incident medium in front of a perfect conductor: 6 k n2 I L (two passes of SPM, each with twice the cross-phase of the counter-propagating
// wave) and the full output field of a core bulk element with n2 L six times larger; (3) the K-photon density of a flat-top pulse, sigma_K rho_n (eta I)^K T,
// with the eta^K integral of the stack by direct quadrature; (4) the stack route equals the table route; (5) CPU / GPU parity (GpuTests).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Materials;
using UltrafastEngine.Physics;
using UltrafastEngine.Plugins.Coatings;
using UltrafastEngine.Plugins.Fitting;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Specs;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Coatings: Level 1 nonlinear coating (K8a)")]
    public class CoatingNonlinearTests
    {
        private const double Lam = 1030e-9;

        private static Material M(double n, double k = 0, string name = null) => Stack.Constant(n, k, name);

        /// <summary>arg r of the stack with every layer cut into <paramref name="slices"/> sublayers whose index is n + s dn(z), dn = n2 I eta(z) at the sublayer
        /// centre; eta from the carrier field. Returns (phi(+s) - phi(-s)) / 2 at frequency omega.</summary>
        private static double SlicedPhase(Material inc, Material sub, List<FilmLayer> layers, double[] n2, double intensity, double thetaRad, bool p, double omegaC, double omega, int slices)
        {
            var sc = ThinFilmFields.Solve(inc, sub, layers, omegaC, inc.IndexAt(omegaC) * Math.Sin(thetaRad), p);
            double n0 = inc.IndexAt(omegaC), s0 = p ? Math.Cos(thetaRad) : 1;   // the solver's fields are relative to a unit tangential incident amplitude
            double Phase(double sign)
            {
                var cut = new List<FilmLayer>();
                for (int l = 0; l < layers.Count; l++)
                {
                    double d = layers[l].ThicknessM, n = layers[l].Material.IndexAt(omegaC);
                    for (int j = 0; j < slices; j++)
                    {
                        // y is measured from the layer bottom; the stack lists layers from the top, so the top sublayer is y near d
                        double y = d * (slices - j - 0.5) / slices;
                        double eta = n / n0 * s0 * s0 * sc.Layers[l].IntensityAt(y);
                        cut.Add(new FilmLayer { Material = M(n + sign * n2[l] * intensity * eta), ThicknessM = d / slices });
                    }
                }
                var r = ThinFilm.Evaluate(omega, thetaRad, ThinFilm.ComplexIndex(inc, omega), ThinFilm.ComplexIndex(sub, omega), cut);
                return p ? r.Rp.Phase : r.Rs.Phase;
            }
            double a = Phase(1), b = Phase(-1);
            double dphi = a - b; while (dphi > Math.PI) dphi -= 2 * Math.PI; while (dphi < -Math.PI) dphi += 2 * Math.PI;
            return dphi / 2;
        }

        private static List<FilmLayer> QuarterWave(Material h, Material l, int pairs, double lam)
        {
            var w = W(lam); var s = new List<FilmLayer>();
            for (int i = 0; i < pairs; i++) { s.Add(new FilmLayer { Material = h, ThicknessM = lam / (4 * h.IndexAt(w)) }); s.Add(new FilmLayer { Material = l, ThicknessM = lam / (4 * l.IndexAt(w)) }); }
            s.Add(new FilmLayer { Material = h, ThicknessM = lam / (4 * h.IndexAt(w)) });
            return s;
        }

        /// <summary>A chirped stack: pairs whose Bragg wavelength runs linearly from 950 to 1110 nm.</summary>
        private static List<FilmLayer> Chirped(Material h, Material l, int pairs)
        {
            var s = new List<FilmLayer>();
            for (int i = 0; i < pairs; i++)
            {
                double lb = 950e-9 + (1110e-9 - 950e-9) * i / (pairs - 1);
                s.Add(new FilmLayer { Material = h, ThicknessM = lb / (4 * h.IndexAt(W(lb))) }); s.Add(new FilmLayer { Material = l, ThicknessM = lb / (4 * l.IndexAt(W(lb))) });
            }
            return s;
        }

        [Test(Category = "coatings", Reference = "brute force: the change of arg r of a sliced transfer matrix (400 sublayers per layer, dn = n2 I eta(z) per sublayer) equals (omega / c) I n2Leff(omega) of the first-order Level 1 weight, at the carrier and 3 % off it, for a quarter-wave stack, a chirped stack and a layer on a near-perfect conductor; s at 0 and 30 degrees (p light is a permittivity tensor: CoatingJonesTests.FirstOrder_EqualsTheBerremanTransferMatrix)", Tolerance = "2e-4 relative (measured 5e-5 for the 1.2 um layer, below 1e-6 for the stacks: midpoint slicing)")]
        public void LevelOneWeight_EqualsTheSlicedTransferMatrix()
        {
            var H = M(2.1, 0, "H"); var Lo = M(1.45, 0, "L"); var air = M(1.0, 0, "air"); var sub = M(1.45, 0, "sub");
            var pec = M(1e-3, 1e4, "conductor");
            var cases = new List<(string name, Material inc, Material sub, List<FilmLayer> layers)>
            {
                ("quarter-wave (HL)^8 H", air, sub, QuarterWave(H, Lo, 8, Lam)),
                ("chirped, 24 pairs", air, sub, Chirped(H, Lo, 24)),
                ("1.2 um layer on a conductor", air, pec, new List<FilmLayer> { new FilmLayer { Material = Lo, ThicknessM = 1.2e-6 } }),
            };
            double wc = W(Lam), I0 = 1e13;
            foreach (var (name, inc, s, layers) in cases)
            {
                var n2 = layers.Select(x => ReferenceEquals(x.Material, H) ? 7e-19 : 2.5e-20).ToArray();
                foreach (var (theta, p) in new[] { (0.0, false), (30.0, false) })
                {
                    double th = theta * Math.PI / 180;
                    foreach (double w in new[] { wc, wc * 1.03 })
                    {
                        var nw = CoatingNonlinearity.Weights(inc, s, layers, n2, th, p, wc, new[] { w });
                        double level1 = w / C * I0 * nw.N2LeffM3PerW[0];
                        double brute = SlicedPhase(inc, s, layers, n2, I0, th, p, wc, w, 400);
                        Assert.Greater(Math.Abs(brute), 1e-7, name + ": a measurable phase");
                        Assert.Close(brute, level1, 2e-4, 0, name + ", " + (p ? "p" : "s") + " at " + theta + " deg, omega / omega_c = " + (w / wc).ToString("F2"));
                        if (w == wc) Assert.Close(nw.N2LeffAtCarrier, nw.N2LeffM3PerW[0], 1e-12, 0, name + ": carrier value");
                    }
                }
            }
        }

        // ------------------------------------------------------------------ the operator in runs
        private const double N2 = 2.5e-20, Area = 1e-8;

        private static JsonObject Tr(string id, params JsonObject[] ops) { var o = O("id", id, "type", "transform"); o.Set("operators", new JsonArray(ops)); return o; }
        private static SystemDescription SysM(JsonObject materials, params JsonObject[] elements)
        {
            var s = O("format", "ultrafast-system", "name", "coating", "materials", materials);
            s.Set("elements", new JsonArray(elements));
            return SystemDescription.FromJson(s);
        }
        private static RunSpec Run(JsonObject pulse, bool ss, int n = 4096, double window = 10e-12, JsonObject compute = null)
        {
            var e = O("grid", O("auto", false, "n", n, "windowS", window), "physics", O("selfSteepening", ss, "raman", false), "stepper", O("tolerance", 1e-10));
            if (compute != null) e.Set("compute", compute);
            return Spec(pulse, e);
        }
        private static JsonObject Pulse(double fwhm, double p) => O("shape", "gaussian", "centerWavelengthM", Lam, "durationFwhmS", fwhm, "peakPowerW", p);
        private static double MaxRelDiff(Complex[] a, Complex[] b)
        {
            double m = a.Max(z => z.Magnitude), d = 0;
            for (int i = 0; i < a.Length; i++) d = Math.Max(d, (a[i] - b[i]).Magnitude);
            return d / m;
        }
        private static JsonObject Conductor() => O("n", 1e-3, "k", 1e7);

        [Test(Category = "transform", Reference = "acceptance: one thick layer matched to the incident medium in front of a perfect conductor is bulk SPM: B = 6 k0 n2 I L (two passes of SPM, each with twice the cross-phase of the counter-propagating wave of the standing wave; Agrawal, Nonlinear Fiber Optics, XPM factor 2), and the output field equals a core bulk element of length L with n2 x 6, with and without self-steepening", Tolerance = "1e-6 (n2 Leff, B); 2e-4 of the peak field (the standing-wave overlap of omega and omega_c changes by 1e-4 over the 1 ps pulse's band)")]
        public void ThickLayerOnAConductor_IsBulkSpm()
        {
            // L = 14 half-waves in the layer: the standing wave fills whole periods, so int |E|^4 dz = 6 L exactly
            double L = 14 * Lam / (2 * 1.45), b = 2.0, fwhm = 4e-12, n2L6 = 6 * N2 * L, p0 = b * Area / (W(Lam) / C * n2L6);
            var mats = O("layer", FlatMaterial(N2), "bulk6", FlatMaterial(6 * N2));
            foreach (bool ss in new[] { false, true })
            {
                var op = O("kind", "coating", "stack", O("incident", "layer", "substrate", Conductor(), "layers", A(O("material", "layer", "thicknessM", L))), "linear", false, "areaM2", Area, "selfSteepening", ss);
                var r = Go(SysM(mats, Tr("m", op)), Run(Pulse(fwhm, p0), ss, 8192, 120e-12));
                var bulk = Go(SysM(mats, O("id", "plate", "type", "bulk", "material", "bulk6", "lengthM", L, "beam", O("kind", "constant", "areaM2", Area))), Run(Pulse(fwhm, p0), ss, 8192, 120e-12));
                Assert.Close(n2L6, r.Records[0].Values["coatingN2LeffM3PerW"], 1e-6, 0, "n2 Leff = 6 n2 L");
                Assert.Close(b, r.Records[0].BIntegralRad, 1e-6, 0, "B = 6 k0 n2 I L");
                Assert.Close(bulk.Records[0].BIntegralRad, r.Records[0].BIntegralRad, 1e-6, 0, "B of the bulk element");
                Assert.Greater(RmsSpectralWidth(bulk.Output) / RmsSpectralWidth(bulk.Input), 2.0, "B = 2 broadens the spectrum (the comparison is not trivial)");
                // the core segment with a flat n2 Leff = 6 n2 L is the bulk element exactly
                var flatOp = O("kind", "coating", "gammaTable", O("wavelengthsNm", new[] { 1030.0 }, "n2LeffM3PerW", new[] { n2L6 }), "areaM2", Area, "selfSteepening", ss);
                var rf = Go(SysM(mats, Tr("m", flatOp)), Run(Pulse(fwhm, p0), ss, 8192, 120e-12));
                Assert.Less(MaxRelDiff(rf.Output.Ax, bulk.Output.Ax), 1e-8, "flat n2 Leff = 6 n2 L: output field = the core bulk element, selfSteepening " + ss);
                // the stack's n2 Leff(omega) differs from 6 n2 L off the carrier by the dephasing of the standing-wave grating (closed form below): a few 1e-4 here
                double d = MaxRelDiff(r.Output.Ax, bulk.Output.Ax);
                Console.WriteLine("    selfSteepening " + ss + ": field difference to the bulk element " + d.ToString("E2"));
                Assert.Less(d, 1e-3, "stack: output field = the core bulk element up to the grating dephasing, selfSteepening " + ss);
            }
        }

        [Test(Category = "coatings", Reference = "closed form for a layer (index n, thickness L = m half-waves at omega_c) matched to the incident medium in front of a perfect conductor: |E|^2 = 4 sin^2(k z), n2 Leff(omega) = 16 n2 int_0^L sin^2(k z) sin^2(k_c z) dz = 4 n2 [L - S(2k) - S(2k_c) + (S(2(k - k_c)) + S(2(k + k_c))) / 2], S(q) = sin(qL) / q; 6 n2 L at omega_c", Tolerance = "1e-6 (the conductor index 1e-3 + 1e7 i)")]
        public void ThickLayerOnAConductor_WeightOffTheCarrier_IsTheClosedForm()
        {
            double n = 1.45, L = 14 * Lam / (2 * n), n2 = N2, wc = W(Lam);
            var layer = M(n, 0, "layer");
            var layers = new List<FilmLayer> { new FilmLayer { Material = layer, ThicknessM = L } };
            var om = new[] { 0.95, 0.99, 1.0, 1.003, 1.02, 1.1 }.Select(f => f * wc).ToArray();
            var nw = CoatingNonlinearity.Weights(layer, M(1e-3, 1e7, "conductor"), layers, new[] { n2 }, 0, false, wc, om);
            double kc = n * wc / C;
            for (int i = 0; i < om.Length; i++)
            {
                double k = n * om[i] / C;
                double S(double q) => Math.Abs(q) < 1e-30 ? L : Math.Sin(q * L) / q;
                // 16 sin^2 sin^2 = 4 (1 - cos 2kz)(1 - cos 2k_c z); int_0^L cos(q z) dz = S(q) = sin(qL) / q; cos a cos b = [cos(a - b) + cos(a + b)] / 2
                double reference = 4 * n2 * (L - S(2 * k) - S(2 * kc) + 0.5 * (S(2 * (k - kc)) + S(2 * (k + kc))));
                Assert.Close(reference, nw.N2LeffM3PerW[i], 1e-6, 0, "omega / omega_c = " + (om[i] / wc).ToString("F3"));
            }
            Assert.Close(6 * n2 * L, nw.N2LeffAtCarrier, 1e-6, 0, "6 n2 L at the carrier");
        }

        /// <summary>A 12-pair quarter-wave mirror at 1030 nm of constant-index H (2.1, n2 7e-19) and L (1.45, n2 2.5e-20) on a 1.45 substrate in air.</summary>
        private static JsonObject QwStack() => O("incident", O("n", 1.0), "substrate", O("n", 1.45), "designWavelengthM", Lam,
            "layers", new JsonArray(Enumerable.Range(0, 25).Select(i => (JsonValue)(i % 2 == 0 ? O("n", 2.1, "name", "H", "qwot", 1.0) : O("n", 1.45, "name", "L", "qwot", 1.0))).ToArray()));
        private static JsonObject QwN2() => O("H", 7e-19, "L", 2.5e-20);

        [Test(Category = "transform", Reference = "consistency: the coating operator's carriers.material and n2M2PerW accept the layer name, the material name, a list of layer indices (FilmLayerSelector); an unknown name is an error that lists the valid names", Tolerance = "identical (0)")]
        public void CoatingOperator_AddressesLayersByNameMaterialAndIndex()
        {
            var flat = O("shape", "superGaussian", "order", 10, "centerWavelengthM", Lam, "durationFwhmS", 300e-15, "peakPowerW", 2e6);
            var fs = FilmStack.FromJson(QwStack(), n => throw new Exception(n));
            var hIdx = new JsonArray(fs.LayerNames.Select((n, i) => (n, i)).Where(x => x.n == "H").Select(x => (JsonValue)x.i));
            string hMat = fs.Layers[fs.LayerNames.IndexOf("H")].Material.Name;
            double Peak(JsonValue material, JsonObject n2)
            {
                var op = O("kind", "coating", "stack", QwStack(), "n2M2PerW", n2, "linear", false, "areaM2", Area,
                    "carriers", O("material", material, "order", 3, "sigmaK", 1e-37, "neutralDensityM3", 2e28, "effectiveMass", 0.5, "frequencyResolved", false));
                return Go(Sys(Tr("m", op)), Run(flat, false, 2048, 5e-12)).Records[0].Values["peakCarrierDensityM3"];
            }
            double byName = Peak("H", O("H", 1e-19, "L", 0.0));
            Assert.True(byName > 1e20, "carriers were made");
            Assert.Close(byName, Peak(hMat, O(hMat, 1e-19, "L", 0.0)), 0, 0, "by material name");
            Assert.Close(byName, Peak(hIdx, O("H", 1e-19, "L", 0.0)), 0, 0, "by layer indices");
            try { Peak("Nb2O5", O("H", 1e-19)); Assert.True(false, "an unknown carriers.material must be an error"); }
            catch (Exception ex) when (!(ex is AssertionException)) { Assert.True(ex.Message.Contains("no layer matches \"Nb2O5\"") && ex.Message.Contains("layer names: H, L"), "error text: " + ex.Message); }
        }

        [Test(Category = "transform", Reference = "K-photon generation (Couairon & Mysyrowicz, Phys. Rep. 441, 47 (2007), eq. 6, no depletion): rho = sigma_K rho_n int (eta I)^K dt for a flat-top (super-Gaussian, order 10) pulse; the stack route counts the carriers with int eta^K dz over the H layers (direct quadrature of the field here), so the mean density over the H layers and the absorbed energy K hbar omega0 A sigma_K rho_n int int (eta I)^K dz dt are exact", Tolerance = "3e-3 (the density is sampled before each time step; depletion about 1e-3)")]
        public void Carriers_FromAStack_FollowTheKPhotonRate()
        {
            int K = 3; double sigma = 1e-37, rhoN = 2e28, p0 = 2e6;
            var flat = O("shape", "superGaussian", "order", 10, "centerWavelengthM", Lam, "durationFwhmS", 300e-15, "peakPowerW", p0);
            var op = O("kind", "coating", "stack", QwStack(), "n2M2PerW", O("H", 0.0, "L", 0.0), "linear", false, "areaM2", Area,
                "carriers", O("material", "H", "order", K, "sigmaK", sigma, "neutralDensityM3", rhoN, "effectiveMass", 0.5, "frequencyResolved", false));
            var r = Go(Sys(Tr("m", op)), Run(flat, false, 4096, 10e-12));
            // reference: int eta^K dz over the H layers by the trapezoidal rule on 4000 points per layer, from the core field solution
            var fs = FilmStack.FromJson(QwStack(), n => throw new Exception(n));
            double wc = r.Output.Grid.ReportOmega;
            var sol = ThinFilmFields.Solve(fs.Incident, fs.Substrate, fs.Layers, wc, 0, false);
            double etaK = 0, thick = 0;
            for (int l = 0; l < fs.Layers.Count; l++)
            {
                if (fs.LayerNames[l] != "H") continue;
                var f = sol.Layers[l]; int m = 4000; double h = f.ThicknessM / m, sum = 0;
                for (int j = 0; j <= m; j++) sum += (j == 0 || j == m ? 0.5 : 1) * Math.Pow(2.1 / 1.0 * f.IntensityAt(j * h), K);
                etaK += sum * h; thick += f.ThicknessM;
            }
            var pin = PulseMetrics.TemporalPower(r.Input); double dt = r.Input.Grid.DTime, intIK = pin.Sum(x => Math.Pow(x / Area, K)) * dt;
            double rhoMean = sigma * rhoN * intIK * etaK / thick;
            Assert.Close(rhoMean, r.Records[0].Values["peakCarrierDensityM3"], 3e-3, 0, "mean density over the H layers = sigma_K rho_n int I^K dt int eta^K dz / L_H");
            var (e, hbar, _) = UltrafastEngine.Physics.PlasmaResponse.RateConstants;
            double absorbed = r.Input.TotalEnergyJ() - r.Output.TotalEnergyJ();
            Assert.Greater(absorbed / r.Input.TotalEnergyJ(), 1e-5, "a measurable absorption");
            Assert.Close(K * hbar * wc * Area * sigma * rhoN * intIK * etaK, absorbed, 3e-3, 0, "absorbed = K hbar omega0 A sigma_K rho_n int I^K dt int eta^K dz");
            double flatTop = sigma * rhoN * Math.Pow(p0 / Area, K) * 300e-15 * etaK / thick;
            Assert.Close(flatTop, rhoMean, 0.1, 0, "the super-Gaussian is close to the flat top sigma rho_n (eta I0)^K T");
            Assert.Greater(r.Records[0].Values["peakLayerCarrierDensityM3"], r.Records[0].Values["peakCarrierDensityM3"], "the most loaded layer has more carriers than the mean");
            // oblique incidence (s, 40 degrees): the footprint A / cos theta0 holds the carriers, so the absorbed energy is int int (eta I)^K dz dt A / cos theta0
            double th = 40 * Math.PI / 180;
            // (Level 1: its K-photon loss is the exact count by construction; Level 1.5 reads the loss out of the reflection at first order, which at 40 degrees
            // also moves the transmitted energy by 0.5 % of the loss; its density is checked below)
            var opO = O("kind", "coating", "stack", QwStack(), "n2M2PerW", O("H", 0.0, "L", 0.0), "linear", false, "areaM2", Area, "aoiDeg", 40.0,
                "carriers", O("material", "H", "order", K, "sigmaK", sigma, "neutralDensityM3", rhoN, "effectiveMass", 0.5, "frequencyResolved", false, "model", "level1"));
            var ro = Go(Sys(Tr("m", opO)), Run(flat, false, 4096, 10e-12));
            var opO15 = O("kind", "coating", "stack", QwStack(), "n2M2PerW", O("H", 0.0, "L", 0.0), "linear", false, "areaM2", Area, "aoiDeg", 40.0,
                "carriers", O("material", "H", "order", K, "sigmaK", sigma, "neutralDensityM3", rhoN, "effectiveMass", 0.5, "frequencyResolved", false));
            var ro15 = Go(Sys(Tr("m", opO15)), Run(flat, false, 4096, 10e-12));
            var so = ThinFilmFields.Solve(fs.Incident, fs.Substrate, fs.Layers, wc, Math.Sin(th), false);
            double etaKo = 0;
            for (int l = 0; l < fs.Layers.Count; l++)
            {
                if (fs.LayerNames[l] != "H") continue;
                var f = so.Layers[l]; int m = 4000; double h = f.ThicknessM / m, sum = 0;
                for (int j = 0; j <= m; j++) sum += (j == 0 || j == m ? 0.5 : 1) * Math.Pow(2.1 * f.IntensityAt(j * h), K);
                etaKo += sum * h;
            }
            Assert.Close(K * hbar * wc * Area * sigma * rhoN * intIK * etaKo / Math.Cos(th), ro.Input.TotalEnergyJ() - ro.Output.TotalEnergyJ(), 3e-3, 0, "40 degrees: absorbed = K hbar omega0 (A / cos theta0) sigma_K rho_n int I^K dt int eta^K dz");
            // Level 1.5 counts the carriers with the time-resolved field: its mean density is the carrier-pattern count times Q (no depletion), and the
            // flat top's wide spectral wings make Q differ from 1 at 40 degrees
            double q40 = ro15.Records[0].Values["coatingQ"];
            Console.WriteLine($"    40 degrees, Level 1.5: density / carrier-pattern count {ro15.Records[0].Values["peakCarrierDensityM3"] / (sigma * rhoN * intIK * etaKo / thick):F5}, Q {q40:F5}");
            Assert.Close(sigma * rhoN * intIK * etaKo / thick * q40, ro15.Records[0].Values["peakCarrierDensityM3"], 3e-3, 0, "40 degrees, Level 1.5: mean density over the H layers = Q x the count");
        }

        [Test(Category = "transform", Reference = "the stack route and the table route are the same operator: n2 Leff(lambda) of the stack as a gammaTable on the grid frequencies with the carrier numbers as table inputs gives the same field; and the spectral-weight segment equals the independent CPU RK4 stepper of the K3 kerr with the same gammaTable", Tolerance = "1e-6 (table spline against the exact weights); 2e-5 (kerr table stepper, as K3)")]
        public void StackRoute_EqualsTheTableRoute_AndTheKerrTableStepper()
        {
            double p0 = 3e9;
            // Level 1 on both routes (a table has no internal field for Level 1.5)
            var carriers = O("material", "H", "order", 4, "sigmaK", 1e-62, "neutralDensityM3", 2e28, "effectiveMass", 0.5, "collisionTimeS", 1e-15, "model", "level1");
            var stackOp = O("kind", "coating", "stack", QwStack(), "n2M2PerW", QwN2(), "linear", false, "areaM2", Area, "carriers", carriers);
            var rs = Go(Sys(Tr("m", stackOp)), Run(Pulse(60e-15, p0), true, 4096, 4e-12));
            Assert.Greater(rs.Records[0].BIntegralRad, 0.2, "a real Kerr phase");
            Assert.Greater(rs.Records[0].Values["peakCarrierDensityM3"], 1e22, "real carriers");
            // the table: n2 Leff on 301 wavelengths from the core weights, carrier numbers from the solution
            var fs = FilmStack.FromJson(QwStack(), n => throw new Exception(n));
            double wc = rs.Output.Grid.ReportOmega;
            // knots on the grid's own frequencies (0.7-1.45 omega_c): the band edges of the stack have narrow resonances of n2 Leff that a coarse table would not hold
            var lam = rs.Output.Grid.OmegaAbsolute.Where(w => w > 0.7 * wc && w < 1.45 * wc).Select(w => 2 * Math.PI * C / w).ToArray();
            var n2 = fs.LayerNames.Select(x => x == "H" ? 7e-19 : 2.5e-20).ToArray();
            var nw = CoatingNonlinearity.Weights(fs.Incident, fs.Substrate, fs.Layers, n2, 0, false, wc, lam.Select(l => W(l)).ToArray(), fs.LayerNames.Select(x => x == "H").ToArray(), 4);
            double L = nw.CarrierThicknessM, eta = Math.Pow(nw.CarrierEtaKIntegralM / L, 0.25), nEff = 2.1 * nw.CarrierEtaKIntegralM / nw.CarrierEtaKPathM;
            var tab = O("wavelengthsM", lam, "n2LeffM3PerW", nw.N2LeffM3PerW);
            var tCarriers = O("order", 4, "sigmaK", 1e-62, "neutralDensityM3", 2e28, "effectiveMass", 0.5, "collisionTimeS", 1e-15, "enhancement", eta, "leffM", L, "layerIndex", nEff);
            var rt = Go(Sys(Tr("m", O("kind", "coating", "gammaTable", tab, "areaM2", Area, "carriers", tCarriers))), Run(Pulse(60e-15, p0), true, 4096, 4e-12));
            Assert.Less(MaxRelDiff(rt.Output.Ax, rs.Output.Ax), 1e-6, "table route = stack route");
            // Kerr alone: the spectral-weight segment against the K3 kerr gammaTable CPU stepper
            var kOnly = Go(Sys(Tr("m", O("kind", "coating", "gammaTable", tab, "areaM2", Area))), Run(Pulse(60e-15, p0), true, 4096, 4e-12));
            var kerr = Go(Sys(Tr("m", O("kind", "kerr", "gammaTable", tab, "areaM2", Area))), Run(Pulse(60e-15, p0), true, 4096, 4e-12));
            Assert.Less(MaxRelDiff(kOnly.Output.Ax, kerr.Output.Ax), 2e-5, "coating (core segment with a spectral weight) = kerr gammaTable (CPU RK4)");
        }

        [Test(Category = "transform", Reference = "energy: a lossless total reflector conserves the pulse energy; the weighted Kerr term in the Hermitian form (G M + M G) / 2 does so for any n2 Leff(omega), including a 30 fs pulse whose spectrum reaches the edges of a chirped stack (B = 0.26 rad); weighting only the output of the drive changed the energy by 1.3e-2 per bounce here", Tolerance = "1e-9")]
        public void KerrWeight_ConservesTheEnergy()
        {
            var stack = GpuTests.ChirpedStack();
            var op = O("kind", "coating", "stack", stack, "n2M2PerW", O("H", 7e-19, "L", 2.5e-20), "linear", false, "areaM2", Area, "selfSteepening", false);
            var r = Go(Sys(Tr("m", op)), Run(Pulse(30e-15, 1.5e9), false, 4096, 2e-12));
            double drift = Math.Abs(r.Output.TotalEnergyJ() / r.Input.TotalEnergyJ() - 1);
            Console.WriteLine("    B " + r.Records[0].BIntegralRad.ToString("F3") + " rad, energy drift " + drift.ToString("E2") + " per bounce");
            Assert.Greater(r.Records[0].BIntegralRad, 0.2, "a real Kerr phase");
            Assert.Less(drift, 1e-9, "energy drift per bounce");
            var flat = O("kind", "coating", "gammaTable", O("wavelengthsNm", new[] { 1030.0 }, "n2LeffM3PerW", new[] { r.Records[0].Values["coatingN2LeffM3PerW"] }), "areaM2", Area, "selfSteepening", false);
            var rf = Go(Sys(Tr("m", flat)), Run(Pulse(30e-15, 1.5e9), false, 4096, 2e-12));
            Assert.Close(rf.Input.TotalEnergyJ(), rf.Output.TotalEnergyJ(), 1e-9, 0, "a flat n2 Leff conserves the energy");
        }
    }
}
