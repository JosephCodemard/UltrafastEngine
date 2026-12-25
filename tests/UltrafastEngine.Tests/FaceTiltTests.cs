// FaceTiltTests.cs -- tilted end faces, Brewster faces, wedges and prism faces (Engine/CompilerCoatedFace.cs, Optics/Face.cs):
// Fresnel transmission at Brewster's angle (Born & Wolf), the deviation and angular dispersion of a wedge (Snell's law), the
// astigmatism of a Brewster plate (Kogelnik et al.), a prism mapped onto faces against the prism before faces existed, an AR-coated
// prism against the transfer matrix, the carrier phase an amplifier reports with its faces, and the time window with dispersive
// faces on an amplifier. Every expected value is computed here from the indices, never from the compiled faces.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Engine;
using UltrafastEngine.Materials;
using UltrafastEngine.Physics;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Element faces: tilted and Brewster faces, wedges, prism faces; amplifier faces in the reported phase and the time window")]
    public class FaceTiltTests
    {
        private const double Lam = 1030e-9;
        private static Material Air => MaterialLibrary.BuiltIn("Air");
        private static Material Fs => MaterialLibrary.BuiltIn("FusedSilica");
        private static Complex Idx(Material m, double w) => ThinFilm.ComplexIndex(m, w);
        private static double Pow2(Complex z) => z.Magnitude * z.Magnitude;

        /// <summary>A lossless two-layer stack listed from the outside inward, and a palindromic chirped stack (24 quarter-wave layers whose
        /// design wavelength runs from 1250 to 1400 nm and back), dispersive in transmission at 1030 nm.</summary>
        private static JsonObject Coatings()
        {
            var chirp = new List<JsonValue>();
            for (int k = 0; k < 24; k++)
            {
                double f = k < 12 ? k / 11.0 : (23 - k) / 11.0;
                double lam = 1250e-9 + 150e-9 * f, n = k % 2 == 0 ? 2.1 : 1.45;
                chirp.Add(O("n", n, "thicknessM", lam / (4 * n)));
            }
            return O("hl", O("kind", "stack", "layers", A(O("material", "SiO2_film", "qwot", 1.0), O("material", "Ta2O5", "qwot", 0.6))),
                     "abs", O("kind", "stack", "layers", A(O("n", 2.0, "k", 0.02, "thicknessM", 100e-9), O("n", 1.45, "thicknessM", 180e-9))),
                     "chirped", O("kind", "stack", "layers", new JsonArray(chirp.ToArray())));
        }

        private static List<FilmLayer> HlLayers()
        {
            var lo = MaterialLibrary.BuiltIn("SiO2_film"); var hi = MaterialLibrary.BuiltIn("Ta2O5");
            double w = W(Lam);
            return new List<FilmLayer> { new FilmLayer { Material = lo, ThicknessM = 1.0 * Lam / (4 * lo.IndexAt(w)) }, new FilmLayer { Material = hi, ThicknessM = 0.6 * Lam / (4 * hi.IndexAt(w)) } };
        }

        private static List<FilmLayer> AbsLayers() => new List<FilmLayer>
        {
            new FilmLayer { Material = FilmStack.Constant(2.0, 0.02), ThicknessM = 100e-9 },
            new FilmLayer { Material = FilmStack.Constant(1.45, 0), ThicknessM = 180e-9 }
        };

        private static List<FilmLayer> Reversed(List<FilmLayer> l) { var r = new List<FilmLayer>(l); r.Reverse(); return r; }

        private static SystemDescription SysC(params JsonObject[] elements)
        {
            var o = O("format", "ultrafast-system", "version", 2, "name", "tilted faces");
            o.Set("coatings", Coatings());
            o.Set("elements", new JsonArray(elements));
            return SystemDescription.FromJson(o);
        }

        private static string CompileError(SystemDescription s)
        {
            try { Compiler.Compile(s, Spec(Gauss(Lam, 100e-15, 1e-9))); return null; }
            catch (Exception ex) { return ex.Message; }
        }

        /// <summary>Largest relative deviation of |A_with|^2 / |A_without|^2 from the expected ratio, x or y component, over the bins above
        /// 1e-4 of the peak.</summary>
        private static double WorstRatio(RunResult with, RunResult without, bool y, Func<double, double> expected)
        {
            Assert.Equal(with.Output.Grid.N, without.Output.Grid.N, "same grid");
            var a = (y ? with.Output.Ay : with.Output.Ax).Select(Pow2).ToArray();
            var b = (y ? without.Output.Ay : without.Output.Ax).Select(Pow2).ToArray();
            double peak = b.Max(), worst = 0;
            var w = with.Output.Grid.OmegaAbsolute;
            for (int i = 0; i < a.Length; i++)
                if (b[i] > 1e-4 * peak) worst = Math.Max(worst, Math.Abs(a[i] / b[i] / expected(w[i]) - 1));
            return worst;
        }

        /// <summary>Born &amp; Wolf (Principles of Optics, sec. 1.5.2) power transmissions of a plane interface from index n1 at the angle
        /// theta1 into n2: T = (n2 cos theta2 / n1 cos theta1) |t|^2, t_s = 2 n1 c1 / (n1 c1 + n2 c2), t_p = 2 n1 c1 / (n2 c1 + n1 c2).</summary>
        private static (double Ts, double Tp, double Theta2) BornWolf(double n1, double n2, double theta1)
        {
            double th2 = Math.Asin(n1 * Math.Sin(theta1) / n2), c1 = Math.Cos(theta1), c2 = Math.Cos(th2);
            double ts = 2 * n1 * c1 / (n1 * c1 + n2 * c2), tp = 2 * n1 * c1 / (n2 * c1 + n1 * c2), f = n2 * c2 / (n1 * c1);
            return (f * ts * ts, f * tp * tp, th2);
        }

        // ------------------------------------------------------------------------------------------ Brewster faces

        [Test(Reference = "Born & Wolf, Principles of Optics, sec. 1.5.2: Fresnel transmission per face; at Brewster's angle T_p = 1 and T_s = sin^2(2 theta_B) per face", Tolerance = "1e-12")]
        public void BrewsterSlab_TransmitsP_Fully_And_S_AsTheBornAndWolfProduct()
        {
            // a fused-silica slab with both faces at Brewster's angle (tiltDeg "brewster": atan(n_glass / n_air) at the carrier), light at 30 deg
            // between x (p) and y (s); per frequency the front face sees the fixed external angle and the back face the refracted internal angle
            JsonObject B(bool faces)
            {
                var o = O("id", "b", "type", "bulk", "material", "FusedSilica", "lengthM", 5e-3);
                if (faces) o.Set("faces", O("tiltDeg", "brewster"));
                return o;
            }
            var pulse = Gauss(Lam, 40e-15, 1e-9); pulse.Set("polarization", O("angleDeg", 30.0));
            var spec = Spec(pulse);
            var with = Go(SysC(B(true)), spec); var without = Go(SysC(B(false)), spec);
            double w0 = W(Lam), thB = Math.Atan(Fs.IndexAt(w0) / Air.IndexAt(w0));
            double Two(double w, bool s)
            {
                double na = Air.IndexAt(w), ng = Fs.IndexAt(w);
                var f = BornWolf(na, ng, thB); var b = BornWolf(ng, na, f.Theta2);
                return s ? f.Ts * b.Ts : f.Tp * b.Tp;
            }
            Assert.Close(0, WorstRatio(with, without, false, w => Two(w, false)), 0, 1e-12, "x (p): T_p,front T_p,back per frequency");
            Assert.Close(0, WorstRatio(with, without, true, w => Two(w, true)), 0, 1e-12, "y (s): T_s,front T_s,back per frequency");
            Assert.Close(1, Two(w0, false), 0, 1e-12, "T_p = 1 at the carrier (Brewster's angle)");
            Assert.Close(Math.Pow(Math.Sin(2 * thB), 4), Two(w0, true), 1e-12, 0, "T_s = sin^4(2 theta_B) at the carrier");
            Assert.True(with.Records[0].LossJ.ContainsKey("fresnel"), "the s reflection is booked as \"fresnel\"");
            Assert.Close(0, with.Records[0].Values["faceDeviationRad"], 0, 1e-15, "parallel faces do not deviate the beam");
        }

        [Test(Reference = "Kogelnik et al., IEEE J. Quantum Electron. 8, 373 (1972): a Brewster plate of internal path L acts as L / n^3 (tangential) and L / n (sagittal) of free space; the tracked beam's TiltedInterface magnifications", Tolerance = "1e-12")]
        public void BrewsterPlate_Astigmatism_IsKogelniksEffectiveDistances()
        {
            // a collimated beam (waist at the input) through 10 mm of fused silica at Brewster's angle; in reduced units q^ = q / n the
            // tangential (x) axis advances by (L / n_g) (n_air / n_g)^2 and the sagittal (y) axis by L / n_g (Kogelnik's L / n^3 and L / n with
            // n = n_g / n_air): the matrix product diag(c1 / c2, c2 / c1) [1, L / n_g; 0, 1] diag(c2 / c1, c1 / c2), c1 / c2 = n_air / n_g.
            double w0b = 0.3e-3, L = 10e-3, lam0 = Lam;
            var spec = Spec(Gauss(Lam, 200e-15, 1e-9), O("inputBeam", O("kind", "gaussian", "w0M", w0b)));
            double w0 = W(Lam), ng = Fs.IndexAt(w0), na = Air.IndexAt(w0);
            var qIn = new Complex(0, Math.PI * w0b * w0b / lam0);
            double Radius(Complex q) => Math.Sqrt(-lam0 / (Math.PI * (1 / q).Imaginary));
            double wx = Radius(qIn + L / ng * (na / ng) * (na / ng)), wy = Radius(qIn + L / ng);
            foreach (var el in new[]
            {
                O("id", "b", "type", "bulk", "material", "FusedSilica", "lengthM", L, "faces", O("tiltDeg", "brewster")),
                O("id", "b", "type", "plate", "material", "FusedSilica", "thicknessM", L * Math.Cos(Math.Atan(na / ng)), "aoiDeg", Math.Atan(ng / na) * 180 / Math.PI),
            })
            {
                var v = Go(SysC(el), spec).Records[0].Values;
                Assert.Close(wx, v["trackedBeamRadiusXM"], 1e-12, 0, el.GetString("type") + ": tangential radius after L / n^3");
                Assert.Close(wy, v["trackedBeamRadiusYM"], 1e-12, 0, el.GetString("type") + ": sagittal radius after L / n");
            }
            Assert.Greater(Math.Abs(wx / wy - 1), 1e-6, "the two axes differ (the reference can tell astigmatism)");
        }

        [Test(Reference = "Fresnel reflection from inside at the internal angle (Born & Wolf sec. 1.5.2): r_p = 0 at Brewster's angle, ghost level r_s^4; delay 2 n_g d cos(theta_t) / c of a plate of thickness d = L cos(theta_t)", Tolerance = "1e-12 (level), 1e-9 (delay)")]
        public void BrewsterSlab_Ghost_IsSPolarisedOnly_WithThePlateDelay()
        {
            double L = 5e-3, w0 = W(Lam);
            var ce = Compiler.Compile(SysC(O("id", "b", "type", "bulk", "material", "FusedSilica", "lengthM", L, "faces", O("tiltDeg", "brewster"), "ghosts", true)),
                Spec(Gauss(Lam, 100e-15, 1e-9))).Elements[0];
            double na = Air.IndexAt(w0), ng = Fs.IndexAt(w0), tt = Math.Atan(na / ng), tOut = Math.Asin(ng * Math.Sin(tt) / na);
            double c1 = Math.Cos(tt), c2 = Math.Cos(tOut);
            double rs = (ng * c1 - na * c2) / (ng * c1 + na * c2), rp = (na * c1 - ng * c2) / (na * c1 + ng * c2);
            Assert.Close(0, rp, 0, 1e-12, "r_p = 0 from inside at Brewster's angle");
            Assert.Close(Math.Pow(rs, 4), ce.Satellites[0].Level, 1e-12, 0, "ghost level r_s^4 (two internal reflections)");
            double h = 1e-4 * w0, ngr = ng + w0 * (Fs.IndexAt(w0 + h) - Fs.IndexAt(w0 - h)) / (2 * h);
            Assert.Close(2 * ngr * L * c1 * c1 / C, ce.Satellites[0].DelayS, 1e-9, 0, "ghost delay 2 n_g d cos(theta_t) / c, d = L cos(theta_t)");
        }

        // ------------------------------------------------------------------------------------------ wedges

        [Test(Reference = "Snell's law at the back face of a wedge entered at normal incidence: deviation = a - arcsin(n sin a), n = n_glass / n_air at the carrier", Tolerance = "1e-9")]
        public void Wedge_DeviatesTheBeamBySnellsLaw()
        {
            double a = 2.0 * Math.PI / 180, w0 = W(Lam), n = Fs.IndexAt(w0) / Air.IndexAt(w0);
            double expected = a - Math.Asin(n * Math.Sin(a));
            foreach (var faces in new[] { (JsonValue)"fresnel", O("back", O("tiltDeg", 2.0)), O("front", O("tiltDeg", 0.0), "back", O("tiltDeg", 2.0)) })
            {
                var el = O("id", "w", "type", "bulk", "material", "FusedSilica", "lengthM", 3e-3, "faces", faces);
                if (faces.Kind == JsonKind.String) el.Set("wedgeDeg", 2.0);
                var r = Go(SysC(el), Spec(Gauss(Lam, 100e-15, 1e-9)));
                Assert.Close(expected, r.Records[0].Values["faceDeviationRad"], 1e-9, 0, "deviation, faces " + faces.ToJson(false));
            }
            // a tilted wedge: front face at 20 deg, back face 3 deg further; deviation = tB - arcsin(n sin(theta_int + wedge)), theta_int from the front face
            double tF = 20 * Math.PI / 180, tB = 23 * Math.PI / 180, ti = Math.Asin(Math.Sin(tF) / n);
            var r2 = Go(SysC(O("id", "w", "type", "bulk", "material", "FusedSilica", "lengthM", 3e-3, "wedgeDeg", 3.0, "faces", O("tiltDeg", 20.0, "back", O("tiltDeg", 23.0)))), Spec(Gauss(Lam, 100e-15, 1e-9)));
            Assert.Close(tB - Math.Asin(n * Math.Sin(ti + tB - tF)), r2.Records[0].Values["faceDeviationRad"], 1e-9, 0, "tilted wedge");
        }

        [Test(Reference = "thin-wedge angular dispersion d delta / d lambda = a d(n_glass / n_air) / d lambda (Snell's law to first order in a), central difference of the Sellmeier indices", Tolerance = "1e-6")]
        public void ThinWedge_AngularDispersion_IsWedgeAngleTimesDnDLambda()
        {
            double a = 0.01 * Math.PI / 180;
            var spec = Spec(Gauss(Lam, 100e-15, 1e-9), O("inputBeam", O("kind", "gaussian", "w0M", 1e-3)));
            var r = Go(SysC(O("id", "w", "type", "bulk", "material", "FusedSilica", "lengthM", 1e-3, "wedgeDeg", 0.01, "faces", "fresnel")), spec);
            double h = 1e-12;
            Func<double, double> nRel = lam => Fs.IndexAt(W(lam)) / Air.IndexAt(W(lam));
            double expected = a * (nRel(Lam + h) - nRel(Lam - h)) / (2 * h);
            Assert.Close(Math.Abs(expected), Math.Abs(r.Records[0].Values["trackedAngularDispersionXRadPerM"]), 1e-6, 0, "angular dispersion of a thin wedge");
        }

        // ------------------------------------------------------------------------------------------ prisms

        [Test(Reference = "the prism before faces existed: two bare (or ideal) Fresnel faces from aoiDeg and apexDeg; faces \"fresnel\" and {fresnel: false} give the same field", Tolerance = "1e-12")]
        public void Prism_BareFacesThroughFaces_EqualThePrismWithoutFaces()
        {
            var pulse = Gauss(Lam, 30e-15, 1e-9); pulse.Set("polarization", O("angleDeg", 40.0));
            var spec = Spec(pulse);
            JsonObject P(params object[] kv)
            {
                var o = O("id", "p", "type", "prism", "material", "FusedSilica", "apexDeg", 60.0, "aoiDeg", 55.0, "pathM", 4e-3);
                foreach (var p in O(kv)) o.Set(p.Key, p.Value);
                return o;
            }
            void Same(RunResult a, RunResult b, string what)
            {
                double worst = 0, peak = a.Output.Ax.Max(z => z.Magnitude) + a.Output.Ay.Max(z => z.Magnitude);
                for (int i = 0; i < a.Output.Grid.N; i++) worst = Math.Max(worst, Math.Max((a.Output.Ax[i] - b.Output.Ax[i]).Magnitude, (a.Output.Ay[i] - b.Output.Ay[i]).Magnitude) / peak);
                Assert.Close(0, worst, 0, 1e-12, what);
            }
            Same(Go(SysC(P()), spec), Go(SysC(P("faces", "fresnel")), spec), "bare faces");
            Same(Go(SysC(P("fresnel", false)), spec), Go(SysC(P("faces", O("fresnel", false))), spec), "ideal faces");
            // the prism's deviation is reported: aoi + exit angle - apex (the classical prism deviation)
            double w0 = W(Lam), n1 = Air.IndexAt(w0), n2 = Fs.IndexAt(w0), t1 = 55 * Math.PI / 180, A0 = 60 * Math.PI / 180;
            double t2 = Math.Asin(n1 * Math.Sin(t1) / n2), t3 = Math.Asin(n2 * Math.Sin(A0 - t2) / n1);
            Assert.Close(t1 + t3 - A0, Go(SysC(P("faces", "fresnel")), spec).Records[0].Values["faceDeviationRad"], 1e-12, 0, "prism deviation theta_1 + theta_4 - A");
        }

        [Test(Reference = "transfer-matrix (Abeles) transmission of the coated faces at their angles, s and p, ThinFilm.Evaluate with explicit layer lists (front: as given from air; back: reversed from the glass)", Tolerance = "1e-12")]
        public void Prism_WithArCoatedFaces_TransmitsTheStackProduct()
        {
            var pulse = Gauss(Lam, 30e-15, 1e-9); pulse.Set("polarization", O("angleDeg", 40.0));
            var spec = Spec(pulse);
            JsonObject P(JsonObject faces) => O("id", "p", "type", "prism", "material", "FusedSilica", "apexDeg", 60.0, "aoiDeg", 55.0, "pathM", 4e-3, "faces", faces);
            var with = Go(SysC(P(O("coating", "hl"))), spec); var without = Go(SysC(P(O("fresnel", false))), spec);
            double w0 = W(Lam), n1 = Air.IndexAt(w0), t1 = 55 * Math.PI / 180, A0 = 60 * Math.PI / 180;
            var hl = HlLayers();
            double T(double w, bool s)
            {
                var f = ThinFilm.Evaluate(w, t1, Idx(Air, w), Idx(Fs, w), hl);
                double tb = Math.Asin(n1 * Math.Sin(t1) / Fs.IndexAt(w)) - A0;
                var b = ThinFilm.Evaluate(w, tb, Idx(Fs, w), Idx(Air, w), Reversed(hl));
                return s ? Pow2(f.Ts) * Pow2(b.Ts) : Pow2(f.Tp) * Pow2(b.Tp);
            }
            Assert.Close(0, WorstRatio(with, without, false, w => T(w, false)), 0, 1e-12, "x (p): T_p,front T_p,back");
            Assert.Close(0, WorstRatio(with, without, true, w => T(w, true)), 0, 1e-12, "y (s): T_s,front T_s,back");
            Assert.Greater(Math.Abs(T(w0, true) / T(w0, false) - 1), 1e-3, "s and p differ at these angles (the test can tell them apart)");
        }

        // ------------------------------------------------------------------------------------------ amplifier: reported phase and time window

        [Test(Reference = "carrier phase and group delay of each face crossing: arg t and d arg t / d omega of the transfer-matrix transmission (ThinFilm.Evaluate, layers per direction), forward passes front-in + back-out, reverse passes back-in + front-out", Tolerance = "1e-10 (phase), 1e-6 (delay)")]
        public void Amplifier_ReportedCarrierPhase_IncludesItsFaces()
        {
            JsonObject Amp(bool faces)
            {
                var o = O("id", "a", "type", "amplifier", "geometry", "multipass", "passes", 3, "medium", "Yb:YAG", "lengthM", 0.004,
                    "inversion", O("fraction", 0.0), "spm", false, "modeRadiusM", 1e-3);
                if (faces) o.Set("faces", O("front", "hl", "back", "abs"));
                return o;
            }
            var spec = Spec(Gauss(Lam, 200e-15, 1e-15));
            var with = Go(SysC(Amp(true)), spec); var without = Go(SysC(Amp(false)), spec);
            var host = MaterialLibrary.BuiltIn("YAG");
            var front = HlLayers(); var back = AbsLayers();
            Complex Crossing(double w, int k)
            {
                switch (k)
                {
                    case 0: return ThinFilm.Evaluate(w, 0, Idx(Air, w), Idx(host, w), front).Ts;            // forward: in through the front
                    case 1: return ThinFilm.Evaluate(w, 0, Idx(host, w), Idx(Air, w), Reversed(back)).Ts;   // forward: out through the back
                    case 2: return ThinFilm.Evaluate(w, 0, Idx(Air, w), Idx(host, w), back).Ts;             // reverse: in through the back
                    default: return ThinFilm.Evaluate(w, 0, Idx(host, w), Idx(Air, w), Reversed(front)).Ts; // reverse: out through the front
                }
            }
            double Pass(Func<double, int, double> f, double w, bool rev) => rev ? f(w, 2) + f(w, 3) : f(w, 0) + f(w, 1);
            double wc = with.Output.Grid.OmegaCenter, wf = with.Output.Grid.FrameOmega;
            Func<double, int, double> phase = (w, k) => Crossing(w, k).Phase;
            Func<double, int, double> delay = (w, k) => { double h = 1e-5 * w; return (Crossing(w + h, k) / Crossing(w - h, k)).Phase / (2 * h); };
            double expPhase = 2 * Pass(phase, wc, false) + Pass(phase, wc, true);
            double expDelay = 2 * Pass(delay, wf, false) + Pass(delay, wf, true);
            var a = with.Records[0].Own; var b = without.Records[0].Own;
            Assert.Greater(Math.Abs(expPhase), 1e-2, "the faces have a carrier phase");
            Assert.Close(expPhase, a.FramePhaseRad - b.FramePhaseRad, 0, 1e-10, "reported carrier phase: host + faces over 3 passes");
            Assert.Close(expDelay, a.FrameDelayS - b.FrameDelayS, 1e-6, 1e-21, "reported delay: host + faces over 3 passes");
        }

        [Test(Reference = "the grid planner's group-delay spread: an amplifier's faces over P passes equal the same faces on a zero-length bulk piece (one pass) and scale with P (palindromic stack); the spread is the stack's transmission group delay (transfer matrix) at the band edge", Tolerance = "1e-9 (equivalences), 2 % (band edge)")]
        public void Amplifier_DispersiveFaces_EnterTheTimeWindow()
        {
            var spec = Spec(Gauss(Lam, 25e-15, 1e-15));
            JsonObject Amp(int passes, bool faces)
            {
                var o = O("id", "a", "type", "amplifier", "geometry", "multipass", "passes", passes, "medium", "Yb:YAG", "lengthM", 0.004,
                    "inversion", O("fraction", 0.0), "spm", false, "modeRadiusM", 1e-3);
                if (faces) o.Set("faces", O("coating", "chirped"));
                return o;
            }
            (double Lo, double Hi) Spread(JsonObject el) { var p = Compiler.Compile(SysC(el), spec).GridPlan; return (p.DelaySpreadMinS, p.DelaySpreadMaxS); }
            var none = Spread(Amp(1, false));
            var one = Spread(Amp(1, true)); var three = Spread(Amp(3, true));
            var bulk = Spread(O("id", "b", "type", "bulk", "material", "YAG", "lengthM", 0.0, "faces", O("coating", "chirped")));
            Assert.Close(0, none.Hi - none.Lo, 0, 1e-18, "an amplifier without faces adds no spread");
            double width = one.Hi - one.Lo;
            Assert.Greater(width, 1e-15, "the chirped faces spread the pulse by more than 1 fs");
            Assert.Close(bulk.Lo, one.Lo, 1e-9, 1e-24, "one pass = the faces on a zero-length bulk piece (min)");
            Assert.Close(bulk.Hi, one.Hi, 1e-9, 1e-24, "one pass = the faces on a zero-length bulk piece (max)");
            Assert.Close(3 * one.Lo, three.Lo, 1e-9, 1e-24, "three passes = 3 x one pass (min)");
            Assert.Close(3 * one.Hi, three.Hi, 1e-9, 1e-24, "three passes = 3 x one pass (max)");
        }

        // ------------------------------------------------------------------------------------------ the tracked beam's tilt, signs

        /// <summary>The lab x tilt of the tracked beam arriving at a probe element placed after <paramref name="elements"/> (what the compiler
        /// hands to the next element, CompilerServices.TiltXRad).</summary>
        private static double TiltAfter(params JsonObject[] elements)
        {
            Plugins.PluginManager.EnsureLoaded();
            lock (Plugins.PluginManager.ElementCompilers)
                Plugins.PluginManager.ElementCompilers["faceTiltProbe"] = (s, e, ce) => ce.Notes.Add("tiltXRad=" + s.TiltXRad.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
            var all = elements.Concat(new[] { O("id", "probe", "type", "faceTiltProbe") }).ToArray();
            var cr = Compiler.Compile(SysC(all), Spec(Gauss(Lam, 100e-15, 1e-9)));
            string note = cr.Elements.First(x => x.Id == "probe").Notes.First(n => n.StartsWith("tiltXRad=", StringComparison.Ordinal));
            return double.Parse(note.Substring(9), System.Globalization.CultureInfo.InvariantCulture);
        }

        private static JsonObject Wedge(string id, double deg) => O("id", id, "type", "bulk", "material", "FusedSilica", "lengthM", 3e-3, "faces", "fresnel", "wedgeDeg", deg);

        [Test(Reference = "Snell's law: a wedge of angle a entered at normal incidence deviates the beam by a - arcsin(n sin a), towards its thick end (the back normal at +a puts the thick end at -x, so the deviation is negative); an odd function of a, so two opposite wedges cancel", Tolerance = "1e-15 rad (absolute)")]
        public void Wedges_DeviateTheTrackedBeam_WithTheSignOfTheDeviation_AndOppositeWedgesCancel()
        {
            double a = 2.0 * Math.PI / 180, n = Fs.IndexAt(W(Lam)) / Air.IndexAt(W(Lam)), dev = a - Math.Asin(n * Math.Sin(a));
            Assert.Less(dev, 0, "the deviation of a positive wedge is negative (towards the thick end at -x)");
            var one = Go(SysC(Wedge("w", 2.0)), Spec(Gauss(Lam, 100e-15, 1e-9)));
            double reported = one.Records[0].Values["faceDeviationRad"];
            Assert.Close(dev, reported, 1e-9, 0, "reported faceDeviationRad");
            double tilt = TiltAfter(Wedge("w", 2.0));
            Assert.Equal(Math.Sign(reported), Math.Sign(tilt), "the tracked beam turns in the sense of faceDeviationRad");
            Assert.Close(reported, tilt, 0, 1e-15, "the tracked beam's x tilt = faceDeviationRad");
            Assert.Close(0, TiltAfter(Wedge("w1", 2.0), Wedge("w2", -2.0)), 0, 1e-15, "two opposite wedges in series: no net tilt");
            Assert.Close(2 * dev, TiltAfter(Wedge("w1", 2.0), Wedge("w2", 2.0)), 1e-12, 0, "two equal wedges: twice the deviation");
        }

        [Test(Reference = "Snell's law with negative angles (odd in the angles) and Born & Wolf Fresnel transmission (even in the angle): a face set with negated tilts and wedge deviates the beam by the negated angle and transmits the same field", Tolerance = "1e-12 (deviation, field)")]
        public void NegativeTiltAndWedge_MirrorThePositiveCase()
        {
            var spec = Spec(Gauss(Lam, 40e-15, 1e-9));
            JsonObject El(double s) => O("id", "w", "type", "bulk", "material", "FusedSilica", "lengthM", 3e-3, "wedgeDeg", s * 3.0, "faces", O("tiltDeg", s * 20.0, "back", O("tiltDeg", s * 23.0)));
            var pos = Go(SysC(El(1)), spec); var neg = Go(SysC(El(-1)), spec);
            double n = Fs.IndexAt(W(Lam)) / Air.IndexAt(W(Lam)), tF = -20 * Math.PI / 180, tB = -23 * Math.PI / 180, ti = Math.Asin(Math.Sin(tF) / n);
            Assert.Close(tB - Math.Asin(n * Math.Sin(ti + tB - tF)), neg.Records[0].Values["faceDeviationRad"], 1e-12, 0, "negative tilts: Snell's law");
            Assert.Close(-pos.Records[0].Values["faceDeviationRad"], neg.Records[0].Values["faceDeviationRad"], 1e-12, 0, "deviation is odd in the angles");
            Assert.Close(neg.Records[0].Values["faceDeviationRad"], TiltAfter(El(-1)), 0, 1e-15, "the tracked beam follows the negative deviation");
            double peak = pos.Output.Ax.Max(z => z.Magnitude), worst = 0;
            for (int i = 0; i < pos.Output.Grid.N; i++) worst = Math.Max(worst, (pos.Output.Ax[i] - neg.Output.Ax[i]).Magnitude);
            Assert.Less(worst / peak, 1e-12, "the same transmitted field for +-tilts");
            // a negative wedge entered at normal incidence
            double a = -2.0 * Math.PI / 180;
            Assert.Close(a - Math.Asin(n * Math.Sin(a)), Go(SysC(Wedge("w", -2.0)), spec).Records[0].Values["faceDeviationRad"], 1e-9, 0, "negative wedge");
        }

        [Test(Reference = "Born & Wolf, Principles of Optics, sec. 1.5.2: a front face at 10 deg (Fresnel T_s, T_p at 10 deg) and a back face at Brewster's angle from inside, atan(n_air / n_glass): T_p,back = 1 at the carrier; per frequency the back face sees theta_int(w) + wedge", Tolerance = "1e-12")]
        public void BrewsterBackFace_BehindATiltedFrontFace_TransmitsPAtTheCarrier()
        {
            var pulse = Gauss(Lam, 40e-15, 1e-9); pulse.Set("polarization", O("angleDeg", 30.0));
            var spec = Spec(pulse);
            var with = Go(SysC(O("id", "b", "type", "bulk", "material", "FusedSilica", "lengthM", 5e-3, "faces", O("front", O("tiltDeg", 10.0), "back", O("tiltDeg", "brewster")))), spec);
            var without = Go(SysC(O("id", "b", "type", "bulk", "material", "FusedSilica", "lengthM", 5e-3)), spec);
            double w0 = W(Lam), tF = 10 * Math.PI / 180, n0a = Air.IndexAt(w0), n0g = Fs.IndexAt(w0);
            double ti0 = Math.Asin(n0a * Math.Sin(tF) / n0g), thBin = Math.Atan(n0a / n0g), wedge = thBin - ti0;
            (double Ts, double Tp) Two(double w)
            {
                double na = Air.IndexAt(w), ng = Fs.IndexAt(w);
                var f = BornWolf(na, ng, tF); var b = BornWolf(ng, na, f.Theta2 + wedge);
                return (f.Ts * b.Ts, f.Tp * b.Tp);
            }
            Assert.Close(0, WorstRatio(with, without, false, w => Two(w).Tp), 0, 1e-12, "x (p): T_p,front(10 deg) T_p,back per frequency");
            Assert.Close(0, WorstRatio(with, without, true, w => Two(w).Ts), 0, 1e-12, "y (s): T_s,front(10 deg) T_s,back per frequency");
            var back = BornWolf(n0g, n0a, thBin);
            Assert.Close(1, back.Tp, 0, 1e-12, "T_p = 1 at the back face at the carrier (Brewster from inside)");
            Assert.Close(tF + wedge - back.Theta2, with.Records[0].Values["faceDeviationRad"], 1e-9, 0, "deviation tB - theta_out, theta_out = atan(n_glass / n_air)");
        }

        // ------------------------------------------------------------------------------------------ no change, errors

        [Test(Reference = "tiltDeg 0 is normal incidence: the output equals faces without a tilt bit for bit", Tolerance = "exact")]
        public void ZeroTilt_IsNormalIncidence_BitForBit()
        {
            var spec = Spec(Gauss(Lam, 40e-15, 1e-9));
            var a = Go(SysC(O("id", "b", "type", "bulk", "material", "FusedSilica", "lengthM", 3e-3, "faces", O("front", "hl", "back", "abs"))), spec);
            var b = Go(SysC(O("id", "b", "type", "bulk", "material", "FusedSilica", "lengthM", 3e-3, "faces", O("tiltDeg", 0.0, "front", O("coating", "hl", "tiltDeg", 0.0), "back", O("coating", "abs")), "wedgeDeg", 0.0)), spec);
            for (int i = 0; i < a.Output.Grid.N; i++) Assert.True(a.Output.Ax[i] == b.Output.Ax[i] && a.Output.Ay[i] == b.Output.Ay[i], "bin " + i);
            Assert.False(b.Records[0].Values.ContainsKey("faceDeviationRad"), "no deviation value at normal incidence");
        }

        [Test(Reference = "contradictory or impossible tilts are errors naming the keys", Tolerance = "exact (messages)")]
        public void TiltAndWedge_Errors_NameTheKeys()
        {
            string m;
            m = CompileError(SysC(O("id", "b", "type", "bulk", "material", "FusedSilica", "lengthM", 1e-3, "wedgeDeg", 1.0, "faces", O("front", O("tiltDeg", 5.0), "back", O("tiltDeg", 7.0)))));
            Assert.True(m != null && m.Contains("wedgeDeg") && m.Contains("faces.back.tiltDeg"), "wedgeDeg against the tilts: " + m);
            m = CompileError(SysC(O("id", "b", "type", "bulk", "material", "FusedSilica", "lengthM", 1e-3, "wedgeDeg", 1.0)));
            Assert.True(m != null && m.Contains("wedgeDeg") && m.Contains("faces"), "wedgeDeg without faces: " + m);
            m = CompileError(SysC(O("id", "p", "type", "plate", "material", "N-BK7", "thicknessM", 1e-3, "faces", O("tiltDeg", 10.0))));
            Assert.True(m != null && m.Contains("tiltDeg") && m.Contains("aoiDeg"), "tiltDeg on a plate: " + m);
            m = CompileError(SysC(O("id", "p", "type", "prism", "material", "FusedSilica", "apexDeg", 60.0, "aoiDeg", 55.0, "faces", O("tiltDeg", 10.0))));
            Assert.True(m != null && m.Contains("tiltDeg") && m.Contains("apexDeg"), "tiltDeg on a prism: " + m);
            m = CompileError(SysC(O("id", "p", "type", "prism", "material", "FusedSilica", "apexDeg", 60.0, "aoiDeg", 55.0, "fresnel", false, "faces", "hl")));
            Assert.True(m != null && m.Contains("\"fresnel\"") && m.Contains("\"faces\""), "fresnel and faces on a prism: " + m);
            m = CompileError(SysC(O("id", "a", "type", "amplifier", "medium", "Yb:YAG", "lengthM", 0.004, "inversion", O("fraction", 0.0), "faces", "fresnel", "wedgeDeg", 1.0)));
            Assert.True(m != null && m.Contains("parallel"), "wedge on an amplifier: " + m);
            m = CompileError(SysC(O("id", "l", "type", "lens", "focalLengthM", 0.5, "material", "N-BK7", "thicknessM", 3e-3, "faces", O("tiltDeg", 5.0))));
            Assert.True(m != null && m.Contains("lens"), "tilted lens faces: " + m);
            m = CompileError(SysC(O("id", "b", "type", "bulk", "material", "FusedSilica", "lengthM", 1e-3, "faces", O("tiltDeg", "steep"))));
            Assert.True(m != null && m.Contains("tiltDeg") && m.Contains("brewster"), "tiltDeg not a number: " + m);
            m = CompileError(SysC(O("id", "b", "type", "bulk", "material", "FusedSilica", "lengthM", 1e-3, "faces", "fresnel", "wedgeDeg", 60.0)));
            Assert.True(m != null && m.Contains("total internal reflection"), "a wedge beyond the critical angle: " + m);
        }
    }
}
