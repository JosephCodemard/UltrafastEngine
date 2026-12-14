// CoatingFaceFollowUpTests.cs -- follow-ups of the nonlinear faces and mirrors (Physics/ThinFilmFields.cs TransmissionWeights, Physics/CoatingNonlinearSegment.cs,
// Engine/CoatingFaceSegment.cs, Engine/CompilerCoatingNonlinear.cs, Engine/Executor.cs, plugins/fitting/src/Backward.cs): the transmission weight near and
// beyond the critical angle, a single layer at oblique incidence against the Airy formula, lossy layers and an absorbing substrate against the finite
// difference of arg t, Level 1 carrier absorption in transmission against the multiphoton count, an amplifier face with gain, a layer named by digits on
// a back face, a pulse with both s and p on an oblique nonlinear mirror, the carrier-phase flag, the energy booking of a Kerr-only coating, the
// pulse-averaged B-integral of a mirror (and with a negative n2), the backward-propagation warning for an amplifier's nonlinear faces, repeated and
// out-of-range layer keys, and the measured size of the mixed-polarisation approximation.
// References: reciprocity (d arg t = k0 dn int w_T dz, central finite difference of arg t from ThinFilm.Evaluate); the Airy formula of a single layer with
// the Fresnel coefficients (Born & Wolf, Principles of Optics, 7th ed., sec. 1.6.4); the K-photon carrier count (each carrier takes K photons of the
// carrier); the Gaussian pulse's shape factor int P^2 dt / (int P dt max P) = 1 / sqrt 2.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Engine;
using UltrafastEngine.Materials;
using UltrafastEngine.Physics;
using UltrafastEngine.Pulses;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Specs;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Coatings: nonlinear faces and mirrors, follow-ups (critical angle, lossy stacks, mixed polarisation, energy and phase bookkeeping)")]
    public class CoatingFaceFollowUpTests
    {
        private const double Lam = 1030e-9, Area = 1e-8;
        private static double W0 => W(Lam);
        private static Material K(double n, double k = 0) => FilmStack.Constant(n, k);
        private static FilmLayer Layer(double n, double d, double k = 0) => new FilmLayer { Material = K(n, k), ThicknessM = d };
        private static List<FilmLayer> Ar() => new List<FilmLayer> { Layer(1.38, 187e-9), Layer(2.1, 41e-9), Layer(1.46, 52e-9), Layer(2.05, 118e-9) };
        private static List<FilmLayer> Rev(List<FilmLayer> l) { var r = new List<FilmLayer>(l); r.Reverse(); return r; }
        private static Material Air => MaterialLibrary.BuiltIn("Air");

        private static Complex T(double w, double th, Material inc, Material sub, List<FilmLayer> layers, bool p)
        {
            var e = ThinFilm.Evaluate(w, th, ThinFilm.ComplexIndex(inc, w), ThinFilm.ComplexIndex(sub, w), layers);
            return p ? e.Tp : e.Ts;
        }
        /// <summary>(1 / k0) d arg t / dn of layer <paramref name="l"/> (a real change of its index, its k kept), central difference with step h.</summary>
        private static double PathFd(double w, double th, Material inc, Material sub, List<FilmLayer> layers, bool p, int l, double h = 1e-6)
        {
            List<FilmLayer> With(double s) => layers.Select((x, i) =>
            {
                if (i != l) return x;
                var n = ThinFilm.ComplexIndex(x.Material, w);
                return new FilmLayer { Material = FilmStack.Constant(n.Real + s, n.Imaginary), ThicknessM = x.ThicknessM };
            }).ToList();
            double d = (T(w, th, inc, sub, With(h), p) / T(w, th, inc, sub, With(-h), p)).Phase;
            return d / (2 * h) / (w / C);
        }
        private static double LossClosure(RunResult r) => Math.Abs(r.Input.TotalEnergyJ() - r.Output.TotalEnergyJ() - r.Records.Sum(x => x.LossJ.Values.Sum())) / r.Input.TotalEnergyJ();

        // ------------------------------------------------------------------------------------------ the critical angle

        [Test(Category = "coatings", Reference = "reciprocity at the critical angle: a back face (glass n 1.5 -> air, the anti-reflection stack seen from inside), 1e-2, 1e-4 and 1e-6 rad below the critical angle, s and p: the layer paths of the transmission weight = (1 / k0) d arg t / dn (central difference of arg t from ThinFilm.Evaluate); the weight stays finite; 1e-4 rad beyond it the weight is 0 at every frequency, the bins are flagged and T = 0", Tolerance = "1e-7 of the largest layer path")]
        public void TransmissionWeight_NearTheCriticalAngle_IsFiniteAndMatchesTheTransferMatrix_AndZeroBeyond()
        {
            var glass = K(1.5); var air = K(1.0); var layers = Rev(Ar());
            double thc = Math.Asin(1.0 / 1.5);
            var ones = new double[layers.Count].Select(_ => 1e-20).ToArray();
            foreach (var p in new[] { false, true })
            {
                double far = 0;
                foreach (var below in new[] { 1e-2, 1e-4, 1e-6 })
                {
                    double th = thc - below;
                    var nw = CoatingNonlinearity.TransmissionWeights(glass, air, layers, ones, th, p, W0, new[] { W0 });
                    double big = nw.LayerPathM.Max(Math.Abs);
                    if (below == 1e-2) far = big;
                    for (int l = 0; l < layers.Count; l++)
                    {
                        double fd = PathFd(W0, th, glass, air, layers, p, l);
                        Assert.Close(fd, nw.LayerPathM[l], 0, 1e-7 * big, (p ? "p" : "s") + ", " + below + " rad below: layer " + l);
                    }
                    Console.WriteLine("    " + (p ? "p" : "s") + ", " + below.ToString("G2") + " rad below the critical angle: largest layer path " + big.ToString("G6") + " m, T = " + nw.TransmittanceAtCarrier.ToString("G4"));
                    Assert.Less(big, 10 * far, "finite near the critical angle");
                    Assert.True(nw.BeyondCritical == null, "no bin beyond the critical angle");
                }
                var beyond = CoatingNonlinearity.TransmissionWeights(glass, air, layers, ones, thc + 1e-4, p, W0, new[] { 0.9 * W0, W0, 1.1 * W0 });
                Assert.True(beyond.N2LeffM3PerW.All(v => v == 0), "weight 0 beyond the critical angle");
                Assert.True(beyond.BeyondCritical != null && beyond.BeyondCritical.All(b => b), "every bin flagged");
                Assert.Close(0, beyond.TransmittanceAtCarrier, 0, 1e-15, "no transmission beyond the critical angle");
            }
        }

        [Test(Category = "coatings", Reference = "the band crosses the critical angle: a fused-silica bulk piece whose back face is tilted 0.001 deg below the critical angle at the carrier (Sellmeier fused silica into catalogue air), with a nonlinear anti-reflection coating; the bluer frequencies meet it beyond the critical angle: a warning names the element, the face and the fix and gives their energy share = the share of the input spectrum where n_FS(omega) sin(tilt) >= n_air(omega); the loss budget closes", Tolerance = "share 1e-3 (G3 in the message); budget 1e-12")]
        public void BandCrossingTheCriticalAngle_Warns_WithTheEnergyShare()
        {
            var fs = MaterialLibrary.BuiltIn("FusedSilica");
            double thc = Math.Asin(Air.IndexAt(W0) / fs.IndexAt(W0)), tilt = thc * 180 / Math.PI - 0.001;
            var coat = O("kind", "stack", "layers", A(O("n", 1.38, "name", "A", "thicknessM", 187e-9), O("n", 2.1, "name", "B", "thicknessM", 41e-9)), "nonlinear", O("n2M2PerW", O("B", 7e-19), "areaM2", Area, "selfSteepening", false));
            var sys = SystemDescription.FromJson(O("format", "ultrafast-system", "version", 2, "name", "critical",
                "elements", A(O("id", "w", "type", "bulk", "material", "FusedSilica", "lengthM", 1e-3, "faces", O("front", O("fresnel", false), "back", O("coating", coat, "tiltDeg", tilt))))));
            var r = Go(sys, Spec(O("shape", "gaussian", "centerWavelengthM", Lam, "durationFwhmS", 100e-15, "peakPowerW", 1e6), O("grid", O("auto", false, "n", 4096, "windowS", 8e-12), "physics", O("raman", false))));
            var w = r.Warnings.FirstOrDefault(x => x.Contains("beyond the critical angle"));
            Assert.True(w != null, "a warning; warnings: " + string.Join(" | ", r.Warnings));
            Assert.True(w.Contains("Element 'w'") && w.Contains("faces.back.coating.nonlinear") && w.Contains("Reduce the face's tilt"), "what, where and the fix: " + w);
            double share = double.Parse(w.Substring(w.IndexOf("): ", StringComparison.Ordinal) + 3).Split(' ')[0], CultureInfo.InvariantCulture);
            var sp = r.Input.SpectralIntensity(); var om = r.Input.Grid.OmegaAbsolute; double tot = sp.Sum(), cut = 0;
            double sn = Math.Sin(tilt * Math.PI / 180);
            for (int i = 0; i < sp.Length; i++) if (om[i] > 0 && fs.IndexAt(om[i]) * sn >= Air.IndexAt(om[i])) cut += sp[i];
            Console.WriteLine("    share beyond the critical angle: warning " + share + ", spectrum " + (cut / tot).ToString("G4"));
            Assert.Greater(cut / tot, 1e-3, "the test pulse does reach beyond the critical angle");
            Assert.Close(cut / tot, share, 1e-3, 0, "the warning's energy share");
            Assert.Close(0, LossClosure(r), 0, 1e-12, "loss budget closes");
        }

        // ------------------------------------------------------------------------------------------ the weight against closed forms and finite differences

        /// <summary>The Airy amplitude transmission of one layer (field amplitudes, Fresnel coefficients; exp(-i omega t), forward exp(+i k z)).</summary>
        private static Complex Airy(double w, double th0, double n0, double n1, double d, double ns, bool p)
        {
            double s0 = n0 * Math.Sin(th0);
            double c0 = Math.Cos(th0), c1 = Math.Sqrt(1 - s0 * s0 / (n1 * n1)), cs = Math.Sqrt(1 - s0 * s0 / (ns * ns));
            Complex R(double na, double ca, double nb, double cb) => p ? (nb * ca - na * cb) / (nb * ca + na * cb) : (na * ca - nb * cb) / (na * ca + nb * cb);
            Complex Tt(double na, double ca, double nb, double cb) => p ? 2 * na * ca / (nb * ca + na * cb) : 2 * na * ca / (na * ca + nb * cb);
            var e = Complex.Exp(Complex.ImaginaryOne * (w / C) * n1 * d * c1);
            return Tt(n0, c0, n1, c1) * Tt(n1, c1, ns, cs) * e / (1 + R(n0, c0, n1, c1) * R(n1, c1, ns, cs) * e * e);
        }

        [Test(Category = "coatings", Reference = "a single layer (n 2.1, 300 nm) between n 1.0 and a substrate of n 1.5 at 50 deg, p and s: the Airy formula with the Fresnel coefficients (Born & Wolf, Principles of Optics, 7th ed., sec. 1.6.4) gives T = (n_s cos theta_s / n0 cos theta0) |t|^2, arg t, and (1 / k0) d arg t / dn1 by a central difference of the closed form = the layer path of the transmission weight", Tolerance = "1e-8")]
        public void SingleLayer_Oblique_TransmissionWeight_IsTheAiryDerivative()
        {
            double n0 = 1.0, n1 = 2.1, d = 300e-9, ns = 1.5, th = 50 * Math.PI / 180, h = 1e-6;
            foreach (var p in new[] { true, false })
            {
                var nw = CoatingNonlinearity.TransmissionWeights(K(n0), K(ns), new List<FilmLayer> { Layer(n1, d) }, new[] { 1e-20 }, th, p, W0, new[] { W0 });
                var ta = Airy(W0, th, n0, n1, d, ns, p);
                double cs = Math.Sqrt(1 - Math.Pow(n0 * Math.Sin(th) / ns, 2));
                double Ta = ns * cs / (n0 * Math.Cos(th)) * ta.Magnitude * ta.Magnitude;
                double fd = (Airy(W0, th, n0, n1 + h, d, ns, p) / Airy(W0, th, n0, n1 - h, d, ns, p)).Phase / (2 * h) / (W0 / C);
                string what = p ? "p" : "s";
                Console.WriteLine("    " + what + " at 50 deg: T " + Ta.ToString("G10") + ", path " + fd.ToString("G10") + " m (weights " + nw.LayerPathM[0].ToString("G10") + ")");
                Assert.Close(Ta, nw.TransmittanceAtCarrier, 1e-12, 0, what + ": T");
                Assert.Close(0, (T(W0, th, K(n0), K(ns), new List<FilmLayer> { Layer(n1, d) }, p) / ta).Phase, 0, 1e-12, what + ": arg t");
                Assert.Close(fd, nw.LayerPathM[0], 1e-8, 0, what + ": layer path = (1 / k0) d arg t / dn");
            }
        }

        [Test(Category = "coatings", Reference = "reciprocity with loss: the anti-reflection stack with an absorbing second layer (k 0.02), and the same stack on an absorbing substrate (n 1.5 + 0.005 i), from air at 0 and 45 deg, s and p: each layer path of the transmission weight = (1 / k0) d arg t / dn for a real change of the layer's index (central difference of arg t from ThinFilm.Evaluate)", Tolerance = "1e-7 of the largest layer path")]
        public void LossyLayer_AndAbsorbingSubstrate_WeightIsTheFiniteDifference()
        {
            var lossy = Ar(); lossy[1] = Layer(2.1, 41e-9, 0.02);
            var cases = new[] { ("absorbing layer", lossy, K(1.5)), ("absorbing substrate", Ar(), K(1.5, 0.005)) };
            foreach (var (name, layers, sub) in cases)
                foreach (var deg in new[] { 0.0, 45.0 })
                    foreach (var p in new[] { false, true })
                    {
                        double th = deg * Math.PI / 180;
                        var nw = CoatingNonlinearity.TransmissionWeights(K(1.0), sub, layers, new double[layers.Count].Select(_ => 1e-20).ToArray(), th, p, W0, new[] { W0 });
                        double big = nw.LayerPathM.Max(Math.Abs);
                        for (int l = 0; l < layers.Count; l++)
                            Assert.Close(PathFd(W0, th, K(1.0), sub, layers, p, l), nw.LayerPathM[l], 0, 1e-7 * big, name + ", " + (p ? "p" : "s") + " at " + deg + " deg: layer " + l);
                    }
        }

        /// <summary>(1 / k0) d arg r / dn of layer <paramref name="l"/> (a real change of its index, its k kept), central difference.</summary>
        private static double PathFdR(double w, double th, Material inc, Material sub, List<FilmLayer> layers, bool p, int l, double h = 1e-6)
        {
            List<FilmLayer> With(double s) => layers.Select((x, i) =>
            {
                if (i != l) return x;
                var n = ThinFilm.ComplexIndex(x.Material, w);
                return new FilmLayer { Material = FilmStack.Constant(n.Real + s, n.Imaginary), ThicknessM = x.ThicknessM };
            }).ToList();
            Complex R(List<FilmLayer> ls) { var e = ThinFilm.Evaluate(w, th, ThinFilm.ComplexIndex(inc, w), ThinFilm.ComplexIndex(sub, w), ls); return p ? e.Rp : e.Rs; }
            return (R(With(h)) / R(With(-h))).Phase / (2 * h) / (w / C);
        }

        [Test(Category = "coatings", Reference = "reciprocity with loss in reflection: a 12-pair quarter-wave mirror whose high-index layers absorb (k 0.005), from n 1.0 at 0 and 30 deg, s and p: each layer path of the reflection weight (CoatingNonlinearity.Weights) = (1 / k0) d arg r / dn for a real change of the layer's index (central difference of arg r from ThinFilm.Evaluate)", Tolerance = "1e-7 of the largest layer path")]
        public void LossyMirror_ReflectionWeightIsTheFiniteDifference()
        {
            var layers = Enumerable.Range(0, 25).Select(i => i % 2 == 0 ? Layer(2.1, Lam / (4 * 2.1), 0.005) : Layer(1.45, Lam / (4 * 1.45))).ToList();
            foreach (var deg in new[] { 0.0, 30.0 })
                foreach (var p in new[] { false, true })
                {
                    double th = deg * Math.PI / 180;
                    var nw = CoatingNonlinearity.Weights(K(1.0), K(1.45), layers, new double[layers.Count].Select(_ => 1e-20).ToArray(), th, p, W0, new[] { W0 });
                    double big = nw.LayerPathM.Max(Math.Abs);
                    for (int l = 0; l < layers.Count; l++)
                        Assert.Close(PathFdR(W0, th, K(1.0), K(1.45), layers, p, l), nw.LayerPathM[l], 0, 1e-7 * big, (p ? "p" : "s") + " at " + deg + " deg: layer " + l);
                }
        }

        [Test(Category = "coatings", Reference = "the K-photon carrier count in transmission: a front face with one layer (n 2.1, 300 nm) on glass (n 1.45), Level 1 carriers only (K = 3, no collision time, Drude reactive), at normal incidence: the absorbed energy = K hbar omega_c rho_n sigma_K A^(1-K) int eta^K dz int P^K dt, eta = (n1 / n0) |E(z)|^2 from the closed-form field of the layer (Simpson, 20001 points), P(t) the input power", Tolerance = "2e-5 (measured 1.26e-5; the grid centre is 2.1e-4 off the carrier, which the response no longer sees: it measured 1.96e-4 while the plasma took k0 at the lattice centre, fixed 2026-12-14): depletion of the neutrals and of the field, and the density sampled before each time step")]
        public void LevelOneCarriers_OnAFace_AbsorbTheKPhotonCount()
        {
            double n1 = 2.1, d = 300e-9, ns = 1.45, sigma = 3e-44, rhoN = 2e28; const int Kp = 3;
            var coat = O("kind", "stack", "layers", A(O("n", n1, "name", "X", "thicknessM", d)),
                "nonlinear", O("n2M2PerW", 0.0, "areaM2", Area, "selfSteepening", false, "carriers", O("material", "X", "order", Kp, "sigmaK", sigma, "neutralDensityM3", rhoN, "effectiveMass", 0.5, "frequencyResolved", false)));
            var sys = SystemDescription.FromJson(O("format", "ultrafast-system", "version", 2, "name", "carriers", "materials", O("g", FlatMaterial(0, ns)),
                "elements", A(O("id", "b", "type", "bulk", "material", "g", "lengthM", 1e-3, "faces", O("front", O("coating", coat), "back", O("fresnel", false))))));
            var r = Go(sys, Spec(O("shape", "gaussian", "centerWavelengthM", Lam, "durationFwhmS", 100e-15, "peakPowerW", 2e9), O("grid", O("auto", false, "n", 4096, "windowS", 4e-12), "physics", O("raman", false), "stepper", O("tolerance", 1e-12))));
            double wc = r.Input.Grid.ReportOmega, n0 = Air.IndexAt(wc), k0 = wc / C, beta = k0 * n1, delta = beta * d;
            var I = Complex.ImaginaryOne;
            var Bm = Math.Cos(delta) - I * (ns / n1) * Math.Sin(delta); var Cm = -I * n1 * Math.Sin(delta) + ns * Math.Cos(delta);
            var rr = (n0 * Bm - Cm) / (n0 * Bm + Cm);
            int m = 20000; double hy = d / m, sum = 0;
            for (int j = 0; j <= m; j++)
            {
                var e = (1 + rr) * (Math.Cos(beta * j * hy) - I * (ns / n1) * Math.Sin(beta * j * hy)) / Bm;
                sum += Math.Pow(n1 / n0 * (e.Magnitude * e.Magnitude), Kp) * (j == 0 || j == m ? 1 : j % 2 == 1 ? 4 : 2);
            }
            double etaK = sum * hy / 3;
            var pw = PulseMetrics.TemporalPower(r.Input); double dt = r.Input.Grid.DTime, pK = pw.Sum(v => Math.Pow(v, Kp)) * dt;
            double hbar = 1.054571817e-34;
            double expected = Kp * hbar * wc * rhoN * sigma * Math.Pow(Area, 1 - Kp) * etaK * pK;
            double got = r.Records[0].LossJ.TryGetValue("absorption", out var a) ? a : 0;
            Console.WriteLine("    grid centre / reported carrier - 1 = " + (r.Input.Grid.OmegaCenter / wc - 1).ToString("E3") + ", frame / reported - 1 = " + (r.Input.Grid.FrameOmega / wc - 1).ToString("E3"));
            Console.WriteLine("    absorbed " + got.ToString("G8") + " J, K-photon count " + expected.ToString("G8") + " J (" + (got / r.Input.TotalEnergyJ()).ToString("E2") + " of the pulse)");
            Assert.Close(expected, got, 2e-5, 0, "absorbed energy = K hbar omega x carriers");
            Assert.Close(0, LossClosure(r), 0, 1e-12, "loss budget closes");
        }

        [Test(Category = "coatings", Reference = "an amplifier with gain crosses its faces on every pass: Ti:sapphire at 800 nm, small-signal gain 2 per pass, 3 passes, 1 ps (gain bandwidth 100 times the pulse's: the shape is kept), a nonlinear front face (an index-matched quarter-wave layer) and an ideal back face; B = k0 P0 / A [n2Leff_T(out) + (n2Leff_T(in) + n2Leff_T(out)) E2 / E0] with the energies after each pass from the record (energyPerPass) and n2 Leff_T solved here", Tolerance = "1e-3 (the peak power is taken from the energy: gain narrowing and the face's Kerr chirp in the host's dispersion change the shape by less)")]
        public void Amplifier_WithGain_FaceB_FollowsTheEnergyOfEachCrossing()
        {
            const double lam = 800e-9; double w0 = W(lam);
            JsonObject Amp()
            {
                var cr0 = Compiler.Compile(Sys(O("id", "a", "type", "amplifier", "geometry", "multipass", "passes", 3, "medium", "Ti:sapphire", "lengthM", 0.004, "inversion", O("smallSignalGain", 2.0, "wavelengthM", lam), "spm", false, "modeRadiusM", 1e-3, "faces", "fresnel")),
                    Spec(Gauss(lam, 1e-12, 1e-9)));
                double nh = cr0.Elements[0].Faces.Inside.IndexAt(w0), nA = Air.IndexAt(w0), nAr = Math.Sqrt(nh * nA);
                var coat = O("kind", "stack", "layers", A(O("n", nAr, "name", "Q", "thicknessM", lam / (4 * nAr))), "nonlinear", O("n2M2PerW", 3e-19, "areaM2", Area));
                return O("id", "a", "type", "amplifier", "geometry", "multipass", "passes", 3, "medium", "Ti:sapphire", "lengthM", 0.004, "inversion", O("smallSignalGain", 2.0, "wavelengthM", lam), "spm", false, "modeRadiusM", 1e-3,
                    "faces", O("front", O("coating", coat), "back", O("fresnel", false)));
            }
            var probe = Compiler.Compile(Sys(Amp()), Spec(Gauss(lam, 1e-12, 1e-9)));
            var host = probe.Elements[0].Faces.Inside;
            double nQ = Math.Sqrt(host.IndexAt(w0) * Air.IndexAt(w0));
            var layer = new List<FilmLayer> { Layer(nQ, lam / (4 * nQ)) };
            double pk0 = 0.001 * Area / (w0 / C * CoatingNonlinearity.TransmissionWeights(Air, host, layer, new[] { 3e-19 }, 0, false, w0, new[] { w0 }).N2LeffAtCarrier);
            var spec = Spec(O("shape", "gaussian", "centerWavelengthM", lam, "durationFwhmS", 1e-12, "peakPowerW", pk0), O("grid", O("auto", false, "n", 4096, "windowS", 40e-12), "physics", O("raman", false)));
            var r = Go(Sys(Amp()), spec);
            double wr = r.Input.Grid.ReportOmega;
            double nOut = CoatingNonlinearity.TransmissionWeights(Air, host, layer, new[] { 3e-19 }, 0, false, wr, new[] { wr }).N2LeffAtCarrier;
            double nIn = CoatingNonlinearity.TransmissionWeights(host, Air, layer, new[] { 3e-19 }, 0, false, wr, new[] { wr }).N2LeffAtCarrier;
            var e = r.Records[0].Arrays.First(x => x.Name.EndsWith("_energyPerPass", StringComparison.Ordinal)).Data;
            double pk = PulseMetrics.TemporalPower(r.Input).Max();
            double expected = wr / C * pk / Area * (nOut + (nIn + nOut) * e[2] / e[0]);
            Console.WriteLine("    gain " + r.Records[0].Values["gain"].ToString("G6") + " (E2 / E0 = " + (e[2] / e[0]).ToString("G6") + "); B = " + r.Records[0].BIntegralRad.ToString("G8") + ", expected " + expected.ToString("G8"));
            Assert.Greater(e[2] / e[0], 2.0, "the amplifier gains");
            Assert.Close(expected, r.Records[0].BIntegralRad, 1e-3, 0, "B over the crossings with gain");
        }

        // ------------------------------------------------------------------------------------------ a back face: layers named by digits

        [Test(Category = "coatings", Reference = "addressing on a back face: layers named \"3\", \"0\", \"2\", \"1\" (from the outside) keep their names when the face is seen from inside, so n2M2PerW {\"2\": n2} is the layer named \"2\" (the third from the outside) = {\"C\": n2} on the same stack with letter names; with letter names the key \"2\" is an index counted from the outside, the same layer. B of the back face equal in the three runs", Tolerance = "1e-12")]
        public void BackFace_DigitNamedLayers_KeepTheirNames_IndicesAreMirrored()
        {
            var l = Ar();
            JsonObject Coat(string[] names, JsonObject n2) => O("kind", "stack", "layers", new JsonArray(l.Select((x, i) => (JsonValue)O("n", x.Material.IndexAt(W0), "name", names[i], "thicknessM", x.ThicknessM)).ToArray()),
                "nonlinear", O("n2M2PerW", n2, "areaM2", Area, "selfSteepening", false));
            double B(JsonObject coat)
            {
                var sys = SystemDescription.FromJson(O("format", "ultrafast-system", "version", 2, "name", "digits", "materials", O("g", FlatMaterial(0, 1.45)),
                    "elements", A(O("id", "b", "type", "bulk", "material", "g", "lengthM", 1e-3, "faces", O("front", O("fresnel", false), "back", O("coating", coat))))));
                return Go(sys, Spec(O("shape", "gaussian", "centerWavelengthM", Lam, "durationFwhmS", 100e-15, "peakPowerW", 1e8), O("grid", O("auto", false, "n", 2048, "windowS", 4e-12), "physics", O("raman", false)))).Records[0].BIntegralRad;
            }
            double digits = B(Coat(new[] { "3", "0", "2", "1" }, O("2", 7e-19)));
            double letters = B(Coat(new[] { "A", "B", "C", "D" }, O("C", 7e-19)));
            double index = B(Coat(new[] { "A", "B", "C", "D" }, O("2", 7e-19)));
            double other = B(Coat(new[] { "A", "B", "C", "D" }, O("D", 7e-19)));
            Console.WriteLine("    B: digit name " + digits.ToString("G8") + ", letter name " + letters.ToString("G8") + ", index " + index.ToString("G8") + " (layer D: " + other.ToString("G8") + ")");
            Assert.Greater(Math.Abs(other / letters - 1), 1e-3, "the layers differ in B (the test can tell them apart)");
            Assert.Close(letters, digits, 1e-12, 0, "a digit name keeps naming its layer");
            Assert.Close(letters, index, 1e-12, 0, "an index counts from the outside");
        }

        // ------------------------------------------------------------------------------------------ mirrors: mixed polarisation, phase flag, energy, pulse-averaged B

        private static JsonArray QwLayers() => new JsonArray(Enumerable.Range(0, 25).Select(i => (JsonValue)(i % 2 == 0 ? O("n", 2.1, "name", "H", "qwot", 1.0) : O("n", 1.45, "name", "L", "qwot", 1.0))).ToArray());
        private static List<FilmLayer> QwFilm() => Enumerable.Range(0, 25).Select(i => i % 2 == 0 ? Layer(2.1, Lam / (4 * 2.1)) : Layer(1.45, Lam / (4 * 1.45))).ToList();
        private static JsonObject Hr(JsonObject carriers = null, bool ss = true, double n2H = 7e-19)
        {
            var nl = O("n2M2PerW", O("H", n2H, "L", 2.5e-20), "areaM2", Area, "selfSteepening", ss);
            if (carriers != null) nl.Set("carriers", carriers);
            return O("kind", "stack", "designWavelengthM", Lam, "layers", QwLayers(), "nonlinear", nl);
        }
        private static SystemDescription MirrorSys(JsonObject coat, double aoiDeg, string topology = null)
        {
            var m = O("id", "m", "type", "mirror", "before", "inc", "after", "sub", "aoiDeg", aoiDeg, "planeOfIncidenceDeg", 0.0, "coating", coat);
            if (topology != null) m.Set("next", "end");
            var s = SystemDescription.FromJson(O("format", "ultrafast-system", "version", 2, "name", "m", "materials", O("inc", O("index", O("kind", "constant", "value", 1.0)), "sub", O("index", O("kind", "constant", "value", 1.45))), "elements", A(m)));
            if (topology != null) s.Topology = topology;
            return s;
        }
        private static RunSpec MirrorRun(double peakW, double angleDeg = 0) =>
            Spec(O("shape", "gaussian", "centerWavelengthM", Lam, "durationFwhmS", 100e-15, "peakPowerW", peakW, "polarization", O("angleDeg", angleDeg)), O("grid", O("auto", false, "n", 4096, "windowS", 8e-12), "physics", O("raman", false), "stepper", O("tolerance", 1e-11)));

        [Test(Category = "coatings", Reference = "a pulse polarised at 30 deg to the s axis (s share cos^2 30 = 0.75) on a nonlinear quarter-wave mirror at 30 deg (Kerr only): B = k0 (0.75 n2Leff_s + 0.25 n2Leff_p) P / A with n2 Leff of s and p solved here (CoatingNonlinearity.Weights), and a warning that names the approximation and the fix; with carriers the same pulse is an error that says how to make the light s or p; a pure s pulse at 30 deg keeps the s weight", Tolerance = "1e-6 (the s share of the sampled pulse)")]
        public void MixedPolarisation_AboveFiveDegrees_KerrOnlyMixesBySharePower_CarriersRefused()
        {
            double th = 30 * Math.PI / 180;
            var n2 = Enumerable.Range(0, 25).Select(i => i % 2 == 0 ? 7e-19 : 2.5e-20).ToArray();
            double Gs = CoatingNonlinearity.Weights(K(1.0), K(1.45), QwFilm(), n2, th, false, W0, new[] { W0 }).N2LeffAtCarrier;
            double Gp = CoatingNonlinearity.Weights(K(1.0), K(1.45), QwFilm(), n2, th, true, W0, new[] { W0 }).N2LeffAtCarrier;
            double p0 = 0.2 * Area / (W0 / C * Gs);
            var r = Go(MirrorSys(Hr(), 30), MirrorRun(p0, 30));
            double pk = PulseMetrics.TemporalPower(r.Input).Max();
            double expected = r.Input.Grid.ReportOmega / C * (0.75 * Gs + 0.25 * Gp) * pk / Area;
            Console.WriteLine("    n2 Leff s " + Gs.ToString("G6") + ", p " + Gp.ToString("G6") + "; B " + r.Records[0].BIntegralRad.ToString("G8") + ", expected " + expected.ToString("G8"));
            Assert.Greater(Math.Abs(Gp / Gs - 1), 1e-2, "s and p differ at 30 deg");
            Assert.Close(expected, r.Records[0].BIntegralRad, 1e-6, 0, "B with the power-share mixture");
            Assert.True(r.Warnings.Any(w => w.Contains("both s and p components") && w.Contains("power shares") && w.Contains("make the light s or p")), "a warning: " + string.Join(" | ", r.Warnings));
            var pure = Go(MirrorSys(Hr(), 30), MirrorRun(p0, 0));
            Assert.Close(pure.Input.Grid.ReportOmega / C * Gs * PulseMetrics.TemporalPower(pure.Input).Max() / Area, pure.Records[0].BIntegralRad, 1e-6, 0, "a pure s pulse keeps the s weight");
            var car = O("material", "H", "order", 3, "sigmaK", 3e-40, "neutralDensityM3", 2e28, "effectiveMass", 0.5, "collisionTimeS", 1e-15, "model", "level1");
            string msg = null;
            try { Go(MirrorSys(Hr(car), 30), MirrorRun(p0, 30)); } catch (Exception ex) { msg = ex.Message; }
            Assert.True(msg != null, "carriers with both components at 30 deg must be an error");
            Assert.True(msg.Contains("free carriers") && msg.Contains("s or p") && msg.Contains("Element 'm'"), "error text: " + msg);
        }

        [Test(Category = "coatings", Reference = "the carrier-phase flag of a Branched run (graph phaseKnown): a linear quarter-wave mirror keeps it; the same mirror with free carriers only (n2 0, Level 1.5) clears it, as a Kerr coating does (the Drude phase is not in the path ledger)", Tolerance = "exact")]
        public void CarriersOnlyCoating_MarksThePhaseUnknown()
        {
            var car = O("material", "H", "order", 3, "sigmaK", 3e-37, "neutralDensityM3", 2e28, "effectiveMass", 0.5, "collisionTimeS", 1e-15);
            var lin = O("kind", "stack", "designWavelengthM", Lam, "layers", QwLayers());
            var nlCar = O("kind", "stack", "designWavelengthM", Lam, "layers", QwLayers(), "nonlinear", O("n2M2PerW", 0.0, "areaM2", Area, "carriers", car));
            var a = Go(MirrorSys(lin, 0, SystemGraph.Branched), MirrorRun(1e9));
            var b = Go(MirrorSys(nlCar, 0, SystemGraph.Branched), MirrorRun(1e9));
            Assert.True(a.Graph.GetBool("phaseKnown", false), "the linear mirror keeps the phase");
            Assert.Greater(b.Records.First(x => x.Id == "m").Values["peakCarrierDensityM3"], 0, "carriers made");
            Assert.True(!b.Graph.GetBool("phaseKnown", true), "the carriers-only coating clears it");
        }

        [Test(Category = "coatings", Reference = "energy booking: a Kerr-only mirror coating with self-steepening (which keeps the photon number, not the energy) books the energy its segment changes as self-steepening and none as absorption or numerical; without self-steepening it keeps the energy (booked as numerical, below 1e-6 of the input) and the photon number is not checked; neither run warns that the conserved quantity changed; the loss budget closes; the record's pulse-averaged B is the peak B times the Gaussian shape factor 1 / sqrt 2 (and the beam-averaged half of it), also in the summary", Tolerance = "budget 1e-12; shape factor 1e-6 (grid sampling)")]
        public void KerrOnlyMirror_BooksSelfSteepening_AndReportsThePulseAveragedB()
        {
            var r = Go(MirrorSys(Hr(null, true, 7e-18), 0), MirrorRun(5e9));
            var rec = r.Records[0];
            Assert.False(rec.LossJ.ContainsKey("absorption"), "no absorption from a Kerr phase");
            Assert.True(rec.LossJ.ContainsKey("self-steepening") && !rec.LossJ.ContainsKey("numerical"), "booked as self-steepening: " + string.Join(", ", rec.LossJ.Keys));
            Assert.False(r.Warnings.Any(w => w.Contains("Kerr-only coating changed")), "the photon number is kept: " + string.Join(" | ", r.Warnings));
            var off = Go(MirrorSys(Hr(null, false, 7e-18), 0), MirrorRun(5e9));
            double numer = off.Records[0].LossJ.TryGetValue("numerical", out var v) ? v : 0;
            Console.WriteLine("    self-steepening booked " + (rec.LossJ["self-steepening"] / r.Input.TotalEnergyJ()).ToString("G3") + " of the input; without it numerical " + (numer / off.Input.TotalEnergyJ()).ToString("G3"));
            Assert.Less(Math.Abs(numer) / off.Input.TotalEnergyJ(), 1e-6, "without self-steepening the energy is kept");
            Assert.False(off.Records[0].LossJ.ContainsKey("self-steepening"), "nothing booked as self-steepening without it");
            Assert.False(off.Warnings.Any(w => w.Contains("Kerr-only coating changed")), "no conservation warning: " + string.Join(" | ", off.Warnings));
            Assert.Close(0, LossClosure(r), 0, 1e-12, "loss budget closes");
            Assert.Greater(rec.BIntegralRad, 0.1, "the mirror has a B");
            Console.WriteLine("    B " + rec.BIntegralRad.ToString("G6") + ", pulse-averaged / peak " + (rec.BIntegralPulseAveragedRad / rec.BIntegralRad).ToString("G8"));
            Assert.Close(1 / Math.Sqrt(2), rec.BIntegralPulseAveragedRad / rec.BIntegralRad, 1e-6, 0, "pulse-averaged B / peak B = 1 / sqrt 2 (Gaussian)");
            Assert.Close(0.5 * rec.BIntegralPulseAveragedRad, rec.BIntegralBeamAveragedRad, 1e-12, 0, "beam-averaged B");
            Assert.True(r.SummaryJson().ToJson(false).Contains("\"bIntegralPulseAveragedRad\""), "in the summary");
        }

        // ------------------------------------------------------------------------------------------ backward propagation of an amplifier with nonlinear faces

        [Test(Category = "coatings", Reference = "contract: backward propagation (fitting plugin) through an amplifier with a nonlinear face with backward.active \"identity\" warns that the faces' Kerr phase is not undone on its own and says what to use instead; the record names it", Tolerance = "message text")]
        public void Backward_AmplifierWithNonlinearFaces_Warns()
        {
            var coat = O("kind", "stack", "layers", A(O("n", 1.35, "name", "Q", "thicknessM", 1064e-9 / (4 * 1.35))), "nonlinear", O("n2M2PerW", 3e-19, "areaM2", Area));
            var sys = Sys(O("id", "a", "type", "amplifier", "geometry", "multipass", "passes", 3, "medium", "Nd:YAG", "lengthM", 0.004, "inversion", O("fraction", 0.0), "spm", false, "modeRadiusM", 1e-3,
                "faces", O("front", O("coating", coat), "back", O("fresnel", false))));
            var bspec = O("format", "ultrafast-run", "pulse", O("shape", "gaussian", "centerWavelengthM", 1064e-9, "durationFwhmS", 1e-12, "peakPowerW", 1e6),
                "grid", O("auto", false, "n", 2048, "windowS", 40e-12), "physics", O("raman", false), "backward", O("regularization", 1e-6, "active", "identity"));
            var bw = Go(sys, RunSpec.FromJson(bspec));
            var w = bw.Warnings.FirstOrDefault(x => x.Contains("nonlinear face coatings"));
            Assert.True(w != null && w.Contains("element 'a'") && w.Contains("identity") && w.Contains("linearized"), "a warning: " + string.Join(" | ", bw.Warnings));
            Assert.True(bw.Records[0].Notes.Any(n => n.Contains("not undone on its own")), "the record names it");
        }

        // ------------------------------------------------------------------------------------------ follow-ups of the physics review

        [Test(Category = "coatings", Reference = "a negative n2 (a self-defocusing coating, both layers): the mirror's B-integral is negative, = -(the same coating with +n2), and the pulse-averaged B = B / sqrt 2 (Gaussian shape factor) with its sign, the beam-averaged half of it", Tolerance = "1e-6 (grid sampling of the shape factor)")]
        public void NegativeN2_Mirror_ReportsANegativePulseAveragedB()
        {
            JsonObject Coat(double sgn) => O("kind", "stack", "designWavelengthM", Lam, "layers", QwLayers(), "nonlinear", O("n2M2PerW", O("H", sgn * 7e-18, "L", sgn * 2.5e-20), "areaM2", Area, "selfSteepening", false));
            var neg = Go(MirrorSys(Coat(-1), 0), MirrorRun(5e9)).Records[0];
            var pos = Go(MirrorSys(Coat(1), 0), MirrorRun(5e9)).Records[0];
            Console.WriteLine("    B " + neg.BIntegralRad.ToString("G6") + " (+n2: " + pos.BIntegralRad.ToString("G6") + "), pulse-averaged " + neg.BIntegralPulseAveragedRad.ToString("G6"));
            Assert.Less(neg.BIntegralRad, -0.1, "a negative B");
            Assert.Close(-pos.BIntegralRad, neg.BIntegralRad, 1e-6, 0, "B(-n2) = -B(+n2)");
            Assert.Close(1 / Math.Sqrt(2), neg.BIntegralPulseAveragedRad / neg.BIntegralRad, 1e-6, 0, "pulse-averaged B / peak B = 1 / sqrt 2, with the sign");
            Assert.Close(0.5 * neg.BIntegralPulseAveragedRad, neg.BIntegralBeamAveragedRad, 1e-12, 0, "beam-averaged B");
        }

        [Test(Category = "coatings", Reference = "contract: FilmLayerSelector.FindKey with a repeated key returns that key (no duplicate-key exception); a back face's n2M2PerW or carriers.material that addresses a layer index beyond the stack (\"7\" of 2 layers) or a negative index (-1) is an error naming the element, the face, the index and the valid range", Tolerance = "message text")]
        public void LayerKeys_RepeatedKeys_AndOutOfRangeIndicesOnABackFace()
        {
            var names = new[] { "A", "B" }; var mats = new[] { "m1", "m2" };
            Assert.Equal("B", FilmLayerSelector.FindKey(names, mats, 1, new[] { "B", "B", "A" }), "a repeated key");
            Assert.Equal("1", FilmLayerSelector.FindKey(names, mats, 1, new[] { "1", "1" }), "a repeated index key");
            string Msg(JsonObject nl)
            {
                var coat = O("kind", "stack", "layers", A(O("n", 1.38, "name", "A", "thicknessM", 187e-9), O("n", 2.1, "name", "B", "thicknessM", 41e-9)), "nonlinear", nl);
                var sys = SystemDescription.FromJson(O("format", "ultrafast-system", "version", 2, "name", "idx",
                    "elements", A(O("id", "w", "type", "bulk", "material", "FusedSilica", "lengthM", 1e-3, "faces", O("back", O("coating", coat))))));
                try { Compiler.Compile(sys, MirrorRun(1e6)); return null; } catch (Exception ex) { return ex.Message; }
            }
            var m1 = Msg(O("n2M2PerW", O("7", 1e-19), "areaM2", Area));
            Assert.True(m1 != null && m1.Contains("element 'w'") && m1.Contains("faces.back") && m1.Contains("layer index 7") && m1.Contains("0 to 1"), "index 7: " + m1);
            var m2 = Msg(O("n2M2PerW", 1e-19, "areaM2", Area, "carriers", O("material", -1.0, "order", 3, "sigmaK", 3e-40, "neutralDensityM3", 2e28, "effectiveMass", 0.5, "model", "level1")));
            Assert.True(m2 != null && m2.Contains("element 'w'") && m2.Contains("layer index -1") && m2.Contains("0 to 1"), "index -1: " + m2);
        }

        [Test(Category = "coatings", Reference = "the size of the power-share approximation: a pulse at 30 deg to s (s share 0.75) on the nonlinear quarter-wave mirror at 30 and at 45 deg (Kerr only): the mixed run's B against an s-only and a p-only run at the same peak power; the warning states the larger relative difference max(|B_mix - B_s|, |B_mix - B_p|) / B_mix as the possible error of each component, and that is the measured one (30 deg: 0.0286, 45 deg: 0.0598, docs/design/limitations.md)", Tolerance = "1e-3 relative (G3 in the message)")]
        public void MixedPolarisation_StatedErrorIsTheMeasuredSpread()
        {
            foreach (var aoi in new[] { 30.0, 45.0 })
            {
                double p0 = 2e9;
                var mixed = Go(MirrorSys(Hr(), aoi), MirrorRun(p0, 30));
                var sOnly = Go(MirrorSys(Hr(), aoi), MirrorRun(p0, 0));
                var pOnly = Go(MirrorSys(Hr(), aoi), MirrorRun(p0, 90));
                double bm = mixed.Records[0].BIntegralRad, bs = sOnly.Records[0].BIntegralRad, bp = pOnly.Records[0].BIntegralRad;
                double measured = Math.Max(Math.Abs(bm - bs), Math.Abs(bm - bp)) / bm;
                var w = mixed.Warnings.First(x => x.Contains("both s and p components"));
                int at = w.IndexOf("may be off by up to ", StringComparison.Ordinal) + "may be off by up to ".Length;
                double stated = double.Parse(w.Substring(at).Split(' ')[0], CultureInfo.InvariantCulture);
                Console.WriteLine("    " + aoi + " deg: B mixed " + bm.ToString("G6") + ", s-only " + bs.ToString("G6") + ", p-only " + bp.ToString("G6") + "; measured " + measured.ToString("G4") + ", stated " + stated);
                Assert.Close(measured, stated, 1e-3, 0, aoi + " deg: the stated error is the measured spread");
            }
        }
    }
}
