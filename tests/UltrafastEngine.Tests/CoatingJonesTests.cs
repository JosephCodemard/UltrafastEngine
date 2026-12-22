// CoatingJonesTests.cs -- the Jones form of the Level 1 Kerr weights (core Physics/CoatingJonesKerr.cs): s and p light together at any angle, for the
// isotropic film tensor d eps_ij ~ (2/3)(E.E*) d_ij + (1/3) E_i* E_j (Maker and Terhune, Phys. Rev. 137, A801 (1965); Boyd, Nonlinear Optics, sec. 4.2).
//
// Algebra checks. For a lossless stack with |r_a| = 1 the standing waves are U_y = sqrt(r_s) f_s, U_x = sqrt(r_p) f_x, U_z = i sqrt(r_p) g with
// f_s, f_x, g real. At the carrier: G_ss = int n^2 f_s^4, G_sp(xpm) = G_ps(xpm) = (2/3) int n^2 f_s^2 (f_x^2 + g^2),
// G_pp = int n^2 [(f_x^2 + g^2)^2 - (4/3) f_x^2 g^2], G_sp(coherent) = (1/3)(r_p / r_s) int n^2 f_s^2 (f_x^2 - g^2), G_ps = conj(G_sp). So the matrix is
// Hermitian, the coherent coupling carries the retardance phase, at normal incidence all reduce to n2 Leff with 2/3 and 1/3, and the pure-p weight is
// lower than int n^2 |E_p|^4 (the isotropic index n2 |E|^2) by (4/3) int n^2 f_x^2 g^2.
//
// References: the 4x4 transfer matrix of Berreman (J. Opt. Soc. Am. 62, 502 (1972)) with the sliced permittivity tensor (first-order exactness);
// nonlinear ellipse rotation B sin(2 chi) / 3 (Boyd, sec. 4.2); energy and photon-number conservation of the Hermitian form.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Engine;
using UltrafastEngine.Materials;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Plugins.Coatings;
using UltrafastEngine.Pulses;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Specs;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Coatings: Jones form of the Level 1 Kerr weights")]
    public class CoatingJonesTests
    {
        private const double Lam = 1030e-9, Area = 1e-8;
        private const double C = PhysicalConstants.SpeedOfLightMPerS;
        private static double Wc => 2 * Math.PI * C / Lam;

        private static Material M(double n, double k = 0) => FilmStack.Constant(n, k);
        private static FilmLayer L(double n, double d) => new FilmLayer { Material = M(n), ThicknessM = d };

        /// <summary>12-pair quarter-wave mirror (25 layers, H first and last), H 2.1 (n2 7e-19), L 1.45 (n2 2.5e-20).</summary>
        private static (List<FilmLayer> layers, double[] n2) Mirror(int pairs = 12)
        {
            var s = new List<FilmLayer>(); var n2 = new List<double>();
            for (int i = 0; i < 2 * pairs + 1; i++)
            {
                double n = i % 2 == 0 ? 2.1 : 1.45;
                s.Add(L(n, Lam / (4 * n))); n2.Add(i % 2 == 0 ? 7e-19 : 2.5e-20);
            }
            return (s, n2.ToArray());
        }

        private static (List<FilmLayer> layers, double[] n2) ThreeLayers() =>
            (new List<FilmLayer> { L(2.1, 135e-9), L(1.45, 260e-9), L(1.9, 90e-9) }, new[] { 7e-19, 2.5e-20, 3e-19 });

        // ------------------------------------------------------------------ (1) normal incidence

        [Test(Reference = "isotropic Kerr tensor at normal incidence: n2 Leff for each component, cross-phase 2/3, coherent 1/3, phase 1 (Boyd, sec. 4.2)", Tolerance = "1e-12 relative")]
        public void NormalIncidence_TermsAreTheVectorKerrTerm()
        {
            var (layers, n2) = Mirror();
            var omegas = new[] { Wc * 0.95, Wc, Wc * 1.05 };
            var j = CoatingNonlinearity.JonesWeights(M(1.0), M(1.45), layers, new CoatingLaws { N2 = n2 }, 0, Wc, omegas);
            var w = CoatingNonlinearity.Weights(M(1.0), M(1.45), layers, n2, 0, false, Wc, omegas);
            var share = new[] { 1.0, 1.0, 2.0 / 3, 2.0 / 3, 1.0 / 3, 1.0 / 3 };
            for (int i = 0; i < 6; i++)
                for (int k = 0; k < omegas.Length; k++)
                    Assert.Close(share[i] * w.N2LeffM3PerW[k], j.Terms[i].Full[k].Real, 1e-12, 0, j.Terms[i].Kind + " " + i + " at bin " + k);
            Assert.Less(Complex.Abs(j.CoherentPhase - 1), 1e-10, "coherent phase");
        }

        [Test(Category = "transform", Reference = "continuity: at aoiDeg = 1e-3 (Jones weights) the four-bounce ellipse-rotation run equals aoiDeg = 0 (the core vector Kerr term)", Tolerance = "1e-8 of the peak field")]
        public void NearlyNormalIncidence_TheJonesSegmentEqualsTheVectorKerrTerm()
        {
            const double fwhm = 1e-12;
            RunResult Go1(double aoi, double p0)
            {
                JsonObject Op() => O("kind", "coating", "stack", CoatingTwoPolarisationTests.QwStack(), "n2M2PerW", O("H", 7e-19, "L", 2.5e-20), "areaM2", Area, "selfSteepening", false, "aoiDeg", aoi);
                return Go(Sys(Transform(Enumerable.Range(0, 4).Select(_ => Op()))), Spec(Pulse(fwhm, p0, 45, 0.25), Grid(false)));
            }
            double g = Go1(0, 1e6).Records[0].Values["coatingN2LeffM3PerW"];
            double p = 0.5 * Area / (Wc / C * g);
            var a = Go1(0, p); var b = Go1(1e-3, p);
            double scale = a.Output.Ax.Max(z => z.Magnitude), d = 0;
            for (int i = 0; i < a.Output.Ax.Length; i++) d = Math.Max(d, Math.Max((a.Output.Ax[i] - b.Output.Ax[i]).Magnitude, (a.Output.Ay[i] - b.Output.Ay[i]).Magnitude) / scale);
            Assert.Less(d, 1e-8, "field difference");
            Assert.Close(a.Records.Sum(r => r.BIntegralRad), b.Records.Sum(r => r.BIntegralRad), 1e-8, 0, "B");
            Assert.True(b.Records[0].Values.ContainsKey("coatingJonesNonHermitian"), "the Jones path ran");
            Assert.False(a.Records[0].Values.ContainsKey("coatingJonesNonHermitian"), "0 deg keeps the vector Kerr term");
        }

        // ------------------------------------------------------------------ (2) pure s

        [Test(Reference = "the single-polarisation s weight and its thin segment (the same physics in the two-component problem with no p light)", Tolerance = "1e-12")]
        public void PureS_AtFortyFiveDegrees_EqualsTheSPath()
        {
            var (layers, n2) = Mirror();
            double th = Math.PI / 4;
            var r = Go(Sys(Transform(new[] { O("kind", "coating", "stack", CoatingTwoPolarisationTests.QwStack(), "n2M2PerW", O("H", 7e-19, "L", 2.5e-20), "areaM2", Area, "linear", false) })),
                Spec(Pulse(60e-15, 3e9), Grid(true)));
            var g = r.Input.Grid;
            var j = CoatingNonlinearity.JonesWeights(M(1.0), M(1.45), layers, new CoatingLaws { N2 = n2 }, th, g.ReportOmega, g.OmegaAbsolute);
            var w = CoatingNonlinearity.Weights(M(1.0), M(1.45), layers, n2, th, false, g.ReportOmega, g.OmegaAbsolute);
            double max = w.N2LeffM3PerW.Max(Math.Abs);
            for (int k = 0; k < g.N; k++) Assert.Less(Math.Abs(j.Terms[0].G[k] - w.N2LeffM3PerW[k]) / max, 1e-12, "weight at bin " + k);

            var jr = Go(Sys(Transform(new[] { O("kind", "coating", "stack", CoatingTwoPolarisationTests.QwStack(), "n2M2PerW", O("H", 7e-19, "L", 2.5e-20), "areaM2", Area, "aoiDeg", 45.0, "linear", false) })),
                Spec(Pulse(60e-15, 3e9), Grid(true)));
            var prob = new CoatingJonesKerrProblem(g, j, Area, ThinLayerSegment.KerrOnlyLengthM, true, 1, false);
            var state = new Complex[prob.Length];
            Array.Copy(r.Input.Ax, 0, state, 0, g.N);
            var o = Steppers.PropagateCpu(prob, state, new StepperSettings { Tolerance = 1e-10 }, new StepStatistics());
            double scale = jr.Output.Ax.Max(z => z.Magnitude), d = 0;
            for (int i = 0; i < g.N; i++) d = Math.Max(d, Math.Max((o[i] - jr.Output.Ax[i]).Magnitude, o[g.N + i].Magnitude) / scale);
            Console.WriteLine("    s path difference " + d.ToString("E2"));
            Assert.Less(d, 1e-12, "field");
        }

        // ------------------------------------------------------------------ (3) first-order exactness

        [Test(Category = "coatings", Reference = "Berreman 4x4 transfer matrix (J. Opt. Soc. Am. 62, 502 (1972)) of 200 sublayers per layer with d eps_ij(z) = 2 (n^2/n0) n2 I [(2/3)(E.E*) d_ij + (1/3) E_i* E_j] from the carrier field, central difference: the reflected change equals i (omega / c) r_a sum G_a,m m for elliptical, pure s and pure p light; 25-layer mirror and a 3-layer stack, 30 and 45 deg, the carrier and 5 % off it", Tolerance = "2e-4 relative")]
        public void FirstOrder_EqualsTheBerremanTransferMatrix() => FirstOrder(false);

        private static void FirstOrder(bool transmission)
        {
            const double I0 = 1e13;
            const int slices = 200;
            var inputs = new[] { (new Complex(1, 0), Complex.Zero), (Complex.Zero, new Complex(1, 0)), (new Complex(0.6, 0), 0.8 * Complex.Exp(Complex.ImaginaryOne * 1.1)) };
            double worst = 0;
            foreach (var (name, (layers, n2)) in new[] { ("mirror", Mirror()), ("3 layers", ThreeLayers()) })
                foreach (double deg in new[] { 30.0, 45.0 })
                {
                    double th = deg * Math.PI / 180, n0 = 1.0, xi = n0 * Math.Sin(th);
                    var omegas = new[] { Wc * 0.95, Wc, Wc * 1.05 };
                    var j = CoatingNonlinearity.JonesWeights(M(1.0), M(1.45), layers, new CoatingLaws { N2 = n2 }, th, Wc, omegas, transmission);
                    var ss = ThinFilmFields.Solve(M(1.0), M(1.45), layers, Wc, xi, false);
                    var sp = ThinFilmFields.Solve(M(1.0), M(1.45), layers, Wc, xi, true);
                    foreach (var (es, ep) in inputs)
                    {
                        // the drive: E = a_s U_s + a_p U_p, a = sqrt(I0) e, U for unit-vector incident fields (physical sign of E_z)
                        var eps0 = new List<Complex[,]>(); var deps = new List<Complex[,]>(); var d = new List<double>();
                        double s0 = Math.Cos(th);
                        for (int l = 0; l < layers.Count; l++)
                        {
                            double thick = layers[l].ThicknessM, n = layers[l].Material.IndexAt(Wc);
                            for (int s = 0; s < slices; s++)
                            {
                                double y = thick * (slices - s - 0.5) / slices;   // height above the layer bottom, sublayers from the top
                                var (bs, _) = ss.Layers[l].At(y);
                                var (bp, cp) = sp.Layers[l].At(y);
                                var e = new[] { ep * s0 * bp, es * bs, ep * (-s0 * xi / (n * n)) * cp };
                                double e2 = e.Sum(v => v.Real * v.Real + v.Imaginary * v.Imaginary);
                                var t = new Complex[3, 3];
                                for (int a = 0; a < 3; a++)
                                    for (int b = 0; b < 3; b++)
                                        t[a, b] = 2 * (n * n / n0) * n2[l] * I0 * ((a == b ? 2.0 / 3.0 * e2 : 0) + 1.0 / 3.0 * Complex.Conjugate(e[a]) * e[b]);
                                eps0.Add(new[,] { { n * n, 0, 0 }, { 0, n * n, 0 }, { 0, 0, (Complex)(n * n) } });
                                deps.Add(t); d.Add(thick / slices);
                            }
                        }
                        Complex[][,] Eps(double sign) => eps0.Select((m, q) =>
                        {
                            var r = new Complex[3, 3];
                            for (int a = 0; a < 3; a++) for (int b = 0; b < 3; b++) r[a, b] = m[a, b] + sign * deps[q][a, b];
                            return r;
                        }).ToArray();
                        var plus = Eps(1); var minus = Eps(-1); var dd = d.ToArray();
                        for (int k = 0; k < omegas.Length; k++)
                        {
                            double w = omegas[k];
                            var rp = Berreman4x4.Solve(1.0, 1.45, xi, w / C, plus, dd);
                            var rm = Berreman4x4.Solve(1.0, 1.45, xi, w / C, minus, dd);
                            Complex dbs = transmission ? ((rp.Tss - rm.Tss) * es + (rp.Tsp - rm.Tsp) * ep) / 2 : ((rp.Rss - rm.Rss) * es + (rp.Rsp - rm.Rsp) * ep) / 2;
                            Complex dbp = transmission ? ((rp.Tps - rm.Tps) * es + (rp.Tpp - rm.Tpp) * ep) / 2 : ((rp.Rps - rm.Rps) * es + (rp.Rpp - rm.Rpp) * ep) / 2;
                            var a = new[] { es, ep };
                            var pred = new Complex[2];
                            foreach (var term in j.Terms)
                            {
                                Complex mono = Complex.Pow(a[0], term.M.S) * Complex.Pow(a[1], term.M.P) * Complex.Pow(Complex.Conjugate(a[0]), term.M.SConj) * Complex.Pow(Complex.Conjugate(a[1]), term.M.PConj);
                                pred[term.Output] += term.Full[k] * mono * I0;
                            }
                            var fs = ThinFilmFields.Solve(M(1.0), M(1.45), layers, w, xi, false);
                            var fp = ThinFilmFields.Solve(M(1.0), M(1.45), layers, w, xi, true);
                            var rs = transmission ? fs.T : fs.R;
                            var rpp = transmission ? fp.T : fp.R;
                            pred[0] *= Complex.ImaginaryOne * (w / C) * rs; pred[1] *= Complex.ImaginaryOne * (w / C) * rpp;
                            double norm = Math.Sqrt(Sq(dbs) + Sq(dbp)), err = Math.Sqrt(Sq(pred[0] - dbs) + Sq(pred[1] - dbp)) / norm;
                            worst = Math.Max(worst, err);
                            Assert.Greater(norm, 1e-10, "a measurable change");
                            Assert.Less(err, 2e-4, name + " " + deg + " deg, omega / omega_c " + (w / Wc) + ", e_s " + es + " e_p " + ep + ": Berreman (" + dbs + ", " + dbp + "), Jones (" + pred[0] + ", " + pred[1] + ")");
                        }
                    }
                }
            Console.WriteLine("    largest relative difference " + worst.ToString("E2"));
        }

        private static double Sq(Complex z) => z.Real * z.Real + z.Imaginary * z.Imaginary;

        [Test(Category = "coatings", Reference = "Berreman 4x4 transfer matrix in transmission (a face): the change of t_ab of the sliced d eps_ij(z), central difference, equals i (omega / c) t_a sum G_a,m m for elliptical, pure s and pure p light; 25-layer mirror and a 3-layer stack, 30 and 45 deg, the carrier and 5 % off it", Tolerance = "2e-4 relative")]
        public void FirstOrder_InTransmission_EqualsTheBerremanTransferMatrix() => FirstOrder(true);

        // ------------------------------------------------------------------ (4) Hermiticity

        [Test(Category = "coatings", Reference = "a lossless stack beyond total internal reflection (|r_s| = |r_p| = 1) has G_sp = conj(G_ps): the coupling is Hermitian", Tolerance = "1e-12")]
        public void LosslessTotalReflection_TheCouplingIsHermitian()
        {
            var (layers, n2) = ThreeLayers();
            var j = CoatingNonlinearity.JonesWeights(M(1.5), M(1.0), layers, new CoatingLaws { N2 = n2 }, Math.PI / 4, Wc, new[] { Wc });   // 1.5 sin 45 = 1.06 > 1: totally reflected
            Assert.Close(1, j.ReflectanceS, 1e-12, 0, "R_s");
            Assert.Close(1, j.ReflectanceP, 1e-12, 0, "R_p");
            Assert.Less(j.NonHermitian, 1e-12, "non-Hermitian part");
            Assert.Greater(j.Terms[4].Carrier.Magnitude, 0.05 * j.Terms[0].Carrier.Magnitude, "a real coherent coupling");
        }

        // ------------------------------------------------------------------ (5) conservation

        [Test(Category = "transform", Reference = "conservation: the rate of the Hermitian form changes no energy (no self-steepening) and no photon number (with it): sum Re(a* da/dz) (/ omega) = 0", Tolerance = "1e-12 of sum |a| |da/dz|")]
        public void HermitianForm_ConservesEnergyAndPhotonNumber()
        {
            var (layers, n2) = Mirror();
            var r = Go(Sys(Transform(new[] { O("kind", "coating", "stack", CoatingTwoPolarisationTests.QwStack(), "areaM2", Area, "linear", false, "n2M2PerW", 0.0) })), Spec(Pulse(30e-15, 1.5e9, 30, 0.3), Grid(false)));
            var g = r.Input.Grid;
            var j = CoatingNonlinearity.JonesWeights(M(1.0), M(1.45), layers, new CoatingLaws { N2 = n2 }, Math.PI / 4, g.ReportOmega, g.OmegaAbsolute);
            foreach (bool ss in new[] { false, true })
            {
                var prob = new CoatingJonesKerrProblem(g, j, Area, 1e-6, ss, 1, false);
                var state = new Complex[prob.Length]; var rate = new Complex[prob.Length];
                Array.Copy(r.Input.Ax, 0, state, 0, g.N); Array.Copy(r.Input.Ay, 0, state, g.N, g.N);
                prob.Nonlinear(state, 0, rate);
                double sum = 0, size = 0;
                for (int i = 0; i < prob.Length; i++)
                {
                    double w = g.OmegaAbsolute[i % g.N], f = ss ? (w > 0 ? g.ReportOmega / w : 0) : 1;
                    sum += f * (Complex.Conjugate(state[i]) * rate[i]).Real; size += f * state[i].Magnitude * rate[i].Magnitude;
                }
                Assert.Greater(size, 0, "a rate");
                Assert.Less(Math.Abs(sum) / size, 1e-12, ss ? "photon number" : "energy");
            }
        }

        // ------------------------------------------------------------------ (6) face in transmission

        [Test(Category = "ner", Reference = "one travelling wave in an index-matched layer at 45 deg (a face in transmission): the isotropic Kerr effect turns an ellipse by B sin(2 chi) / 3, B = (omega / c) n2 I L / cos theta (Boyd, sec. 4.2), and keeps circular light circular", Tolerance = "B 1e-8, rotation 1e-6, circular state 1e-9")]
        public void MatchedFaceInTransmission_TurnsAnEllipseByBoydAndKeepsCircularLight()
        {
            const double n = 1.5, n2 = 5e-20, len = 20e-6, fwhm = 1e-12, theta = Math.PI / 4;
            var layers = new List<FilmLayer> { L(n, len) };
            double i0 = 0.5 / (Wc / C * n2 * len / Math.Cos(theta)), p0 = i0 * Area;   // B = 0.5 rad for linear light
            foreach (double chi in new[] { 0.25, -0.25, Math.PI / 4 })
            {
                var r = Go(Sys(Transform(new[] { O("kind", "coating", "stack", CoatingTwoPolarisationTests.QwStack(), "areaM2", Area, "linear", false, "n2M2PerW", 0.0) })), Spec(Pulse(fwhm, p0, 45, chi), Grid(false)));
                var g = r.Input.Grid;
                var j = CoatingNonlinearity.JonesWeights(M(n), M(n), layers, new CoatingLaws { N2 = new[] { n2 } }, theta, g.ReportOmega, g.OmegaAbsolute, true);
                var prob = new CoatingJonesKerrProblem(g, j, Area, 1e-6, false, 1, false);
                var state = new Complex[prob.Length];
                Array.Copy(r.Input.Ax, 0, state, 0, g.N); Array.Copy(r.Input.Ay, 0, state, g.N, g.N);
                double b = prob.PeakB(state);
                var o = Steppers.PropagateCpu(prob, state, new StepperSettings { Tolerance = 1e-11 }, new StepStatistics());
                var ix = r.Input.TemporalAx(); var iy = r.Input.TemporalAy();
                var outp = r.Input.WithSpectrum(o.Take(g.N).ToArray(), o.Skip(g.N).ToArray());
                var ox = outp.TemporalAx(); var oy = outp.TemporalAy();
                int k = 0; double pk = 0;
                for (int i = 0; i < g.N; i++) { double v = Sq(ix[i]) + Sq(iy[i]); if (v > pk) { pk = v; k = i; } }
                double bl = Wc / C * n2 * len / Math.Cos(theta) * pk / Area;
                double s3 = 2 * (Complex.Conjugate(ix[k]) * iy[k]).Imaginary / pk;
                Assert.Close(bl * (1 - s3 * s3 / 3), b, 1e-8, 0, "B (chi = " + chi + ")");
                if (chi == Math.PI / 4)
                {
                    double dev = 0;
                    for (int i = 0; i < g.N; i++) if (ix[i].Magnitude > 1e-3 * Math.Sqrt(pk)) dev = Math.Max(dev, (oy[i] / ox[i] - iy[i] / ix[i]).Magnitude);
                    Assert.Less(dev, 1e-9, "circular light stays circular");
                }
                else
                {
                    double Az(Complex x, Complex y) => 0.5 * Math.Atan2(2 * (x * Complex.Conjugate(y)).Real, Sq(x) - Sq(y));
                    double rot = Az(ox[k], oy[k]) - Az(ix[k], iy[k]);
                    Assert.Close(bl * s3 / 3, rot, 1e-6, 0, "rotation (chi = " + chi + ")");
                }
            }
        }

        // ------------------------------------------------------------------ (7) the pure-p correction

        [Test(Category = "coatings", Reference = "the pure-p weight of the isotropic film tensor is below that of an index n2 |E|^2 (E_x and E_z in quadrature) at oblique incidence and equal at normal incidence; the two are printed for the 25-layer test mirror", Tolerance = "sign; 1e-12 at normal incidence")]
        public void PureP_WeightIsBelowTheIsotropicIndexForm()
        {
            var (layers, n2) = Mirror();
            foreach (double deg in new[] { 0.0, 30.0, 45.0 })
            {
                double th = deg * Math.PI / 180, xi = Math.Sin(th), s0 = Math.Cos(th);
                var sol = ThinFilmFields.Solve(M(1.0), M(1.45), layers, Wc, xi, true);
                double old = 0;
                for (int l = 0; l < layers.Count; l++)
                {
                    var f = sol.Layers[l];
                    Complex cB = s0 * s0, cC = -s0 * s0 * xi * xi / (f.Nc * f.Nc * f.Nc * f.Nc);
                    old += n2[l] * f.N * s0 * s0 * (f.Nc / s0 * f.SquareProductIntegral(f, cB, cC) / sol.R).Real;
                }
                var w = CoatingNonlinearity.Weights(M(1.0), M(1.45), layers, n2, th, true, Wc, new[] { Wc });
                var j = CoatingNonlinearity.JonesWeights(M(1.0), M(1.45), layers, new CoatingLaws { N2 = n2 }, th, Wc, new[] { Wc });
                Console.WriteLine("    " + deg + " deg: pure-p n2 Leff " + w.N2LeffAtCarrier.ToString("G6") + " m^3/W, isotropic-index form " + old.ToString("G6") + ", ratio old / new " + (old / w.N2LeffAtCarrier).ToString("F4"));
                Assert.Close(w.N2LeffAtCarrier, j.Terms[1].Full[0].Real, 1e-10, 0, "the single-polarisation weight is the Jones self term");
                if (deg == 0) Assert.Close(old, w.N2LeffAtCarrier, 1e-12, 0, "normal incidence");
                else Assert.Greater(old - w.N2LeffAtCarrier, 0.01 * old, "lower at oblique incidence");
            }
        }

        // ------------------------------------------------------------------ helpers

        private static JsonObject Transform(IEnumerable<JsonObject> ops)
        {
            var o = O("id", "m", "type", "transform");
            o.Set("operators", new JsonArray(ops.Select(x => (JsonValue)x).ToArray()));
            return o;
        }
        private static JsonObject Grid(bool steep) =>
            O("grid", O("auto", false, "n", 4096, "windowS", steep ? 4e-12 : 12e-12), "physics", O("selfSteepening", steep, "raman", false), "stepper", O("tolerance", 1e-10));
        private static JsonObject Pulse(double fwhm, double p, double? angleDeg = null, double chi = 0)
        {
            var o = O("shape", "gaussian", "centerWavelengthM", Lam, "durationFwhmS", fwhm, "peakPowerW", p);
            if (angleDeg != null) o.Set("polarization", O("angleDeg", angleDeg.Value, "ellipticity", Math.Tan(chi)));
            return o;
        }
    }
}
