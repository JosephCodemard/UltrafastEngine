// FaceTests.cs -- the end faces of elements ("faces": coating or bare Fresnel on the front and back face, flat, normal
// incidence, linear; Engine/CompilerCoatedFace.cs, Optics/Face.cs). Each test compares with the thin-film transfer-matrix
// result of the same stack (ThinFilm.Evaluate), with a closed-form Fresnel value, or with the run without faces.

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
    [TestArea("Element faces: coated and bare end faces of bulk pieces, crystals, gain media, amplifiers, lenses, waveplates, Faraday rotators, polarisers and plates")]
    public class FaceTests
    {
        private const double Lam = 1030e-9;

        /// <summary>Two-layer lossless stack (Ta2O5 / SiO2 quarter waves at 1030 nm), listed from the outside inward; and an absorbing
        /// two-layer stack whose reflection depends on the side the light comes from.</summary>
        private static JsonObject Coatings() => O(
            "hl", O("kind", "stack", "layers", A(O("material", "SiO2_film", "qwot", 1.0), O("material", "Ta2O5", "qwot", 0.6))),
            "mgf2", O("kind", "stack", "layers", A(O("material", "MgF2", "qwot", 1.0))),
            "abs", O("kind", "stack", "layers", A(O("n", 2.0, "k", 0.02, "thicknessM", 100e-9), O("n", 1.45, "thicknessM", 180e-9))),
            "abs2", O("kind", "stack", "layers", A(O("n", 1.8, "k", 0.05, "thicknessM", 150e-9), O("n", 2.2, "thicknessM", 90e-9), O("n", 1.45, "k", 0.01, "thicknessM", 120e-9))),
            "ar1", O("kind", "ar", "R", 0.01));

        private static SystemDescription SysC(params JsonObject[] elements) => SysCM(null, elements);

        /// <summary>The coatings above, the given materials (may be null) and elements.</summary>
        private static SystemDescription SysCM(JsonObject materials, params JsonObject[] elements)
        {
            var o = O("format", "ultrafast-system", "version", 2, "name", "faces");
            o.Set("coatings", Coatings());
            if (materials != null) o.Set("materials", materials);
            o.Set("elements", new JsonArray(elements));
            return SystemDescription.FromJson(o);
        }

        private static List<FilmLayer> Layers(string name)
        {
            Material M(string n) => MaterialLibrary.BuiltIn(n);
            double d(Material m, double q) => q * Lam / (4 * m.IndexAt(W(Lam)));
            switch (name)
            {
                case "hl": return new List<FilmLayer> { new FilmLayer { Material = M("SiO2_film"), ThicknessM = d(M("SiO2_film"), 1.0) }, new FilmLayer { Material = M("Ta2O5"), ThicknessM = d(M("Ta2O5"), 0.6) } };
                case "mgf2": return new List<FilmLayer> { new FilmLayer { Material = M("MgF2"), ThicknessM = d(M("MgF2"), 1.0) } };
                case "abs2":
                    return new List<FilmLayer>
                    {
                        new FilmLayer { Material = FilmStack.Constant(1.8, 0.05), ThicknessM = 150e-9 },
                        new FilmLayer { Material = FilmStack.Constant(2.2, 0), ThicknessM = 90e-9 },
                        new FilmLayer { Material = FilmStack.Constant(1.45, 0.01), ThicknessM = 120e-9 }
                    };
                default:
                    return new List<FilmLayer>
                    {
                        new FilmLayer { Material = FilmStack.Constant(2.0, 0.02), ThicknessM = 100e-9 },
                        new FilmLayer { Material = FilmStack.Constant(1.45, 0), ThicknessM = 180e-9 }
                    };
            }
        }

        private static List<FilmLayer> Reversed(List<FilmLayer> l) { var r = new List<FilmLayer>(l); r.Reverse(); return r; }

        private static Complex Idx(Material m, double w) => ThinFilm.ComplexIndex(m, w);
        private static Material Air => MaterialLibrary.BuiltIn("Air");

        private static double[] Spectrum(RunResult r) => r.Output.Ax.Select((a, i) => a.Magnitude * a.Magnitude + r.Output.Ay[i].Magnitude * r.Output.Ay[i].Magnitude).ToArray();

        /// <summary>Largest relative deviation of (with / without) from the expected ratio, over the bins above 1e-4 of the peak (below, the
        /// round-off of the crystal's Fourier transforms, ~1e-16 of the peak, is no longer small against 1e-12 of the bin).</summary>
        private static double WorstRatio(RunResult with, RunResult without, Func<double, double> expected, double floor = 1e-4)
        {
            Assert.Equal(with.Output.Grid.N, without.Output.Grid.N, "same grid");
            var a = Spectrum(with); var b = Spectrum(without); double peak = b.Max(); double worst = 0;
            var w = with.Output.Grid.OmegaAbsolute;
            for (int i = 0; i < a.Length; i++)
                if (b[i] > floor * peak) worst = Math.Max(worst, Math.Abs(a[i] / b[i] / expected(w[i]) - 1));
            return worst;
        }

        private static string CompileError(SystemDescription s)
        {
            try { Compiler.Compile(s, Spec(Gauss(Lam, 100e-15, 1e-9))); return null; }
            catch (Exception ex) { return ex.Message; }
        }

        // ------------------------------------------------------------------------------------------ transmission

        [Test(Reference = "transfer-matrix (Abeles) transmission of each face, ThinFilm.Evaluate; layers from the outside inward, reversed for the exit face", Tolerance = "1e-12")]
        public void Crystal_WithArFaces_SpectrumIsTheProductOfTheFaceTransmissions()
        {
            JsonObject X(bool faces)
            {
                var o = O("id", "x", "type", "crystal", "crystal", "BBO", "lengthM", 1e-3, "interaction", O("process", "shg", "type", "I"),
                    "beam", O("kind", "constant", "radiusM", 1e-3), "chi3", false, "output", "fundamental");
                if (faces) o.Set("faces", O("front", "mgf2", "back", O("coating", "hl")));
                return o;
            }
            // 1e-18 J: the second-harmonic depletion, which the faces change by their transmission, stays below 1e-14 (it is ~1e-12 at 1e-15 J)
            var spec = Spec(Gauss(Lam, 60e-15, 1e-18), O("grid", O("auto", false, "n", 1 << 12, "windowS", 4e-12)));
            var with = Go(SysC(X(true)), spec); var without = Go(SysC(X(false)), spec);
            var nx = new Material { Name = "BBO x", Index = Crystals.CrystalLibrary.Get("BBO", double.NaN).Nx };
            double T(double w)
            {
                var tf = ThinFilm.Evaluate(w, 0, Idx(Air, w), Idx(nx, w), Layers("mgf2")).Ts;
                var tb = ThinFilm.Evaluate(w, 0, Idx(nx, w), Idx(Air, w), Reversed(Layers("hl"))).Ts;
                return tf.Magnitude * tf.Magnitude * tb.Magnitude * tb.Magnitude;
            }
            Assert.Close(0, WorstRatio(with, without, T), 0, 1e-12, "out / in = |t_f|^2 |t_b|^2 per frequency");
            Assert.True(with.Records[0].LossJ.ContainsKey("coating"), "the faces' reflection is booked as \"coating\"");
        }

        [Test(Reference = "energy conservation: input - output = sum of the booked losses", Tolerance = "1e-12")]
        public void Bulk_WithAbsorbingCoatedFace_LossBudgetCloses()
        {
            var sys = SysC(O("id", "b", "type", "bulk", "material", "FusedSilica", "lengthM", 5e-3, "faces", O("front", "abs", "back", "fresnel")));
            var r = Go(sys, Spec(Gauss(Lam, 50e-15, 1e-9)));
            double lost = r.Records.Sum(x => x.LossJ.Values.Sum());
            double ein = r.Input.TotalEnergyJ(), eout = r.Output.TotalEnergyJ();
            Assert.Close(ein, eout + lost, 1e-12, 0, "input = output + losses");
            Assert.Greater(r.Records[0].LossJ["coating"], 0, "the coated front face books its loss as \"coating\"");
            Assert.Greater(r.Records[0].LossJ["fresnel"], 0, "the bare back face books its loss as \"fresnel\"");
        }

        [Test(Reference = "Fresnel transmission 1 - ((n - 1) / (n + 1))^2 of each face at normal incidence", Tolerance = "1e-12")]
        public void FresnelFaces_OnEveryElementKind_TransmitOneMinusRSquared()
        {
            var kinds = new (string Id, JsonObject El)[]
            {
                ("bulk", O("id", "bulk", "type", "bulk", "material", "FusedSilica", "lengthM", 2e-3)),
                ("medium", O("id", "medium", "type", "medium", "material", "N-BK7", "lengthM", 2e-3)),
                ("lens", O("id", "lens", "type", "lens", "focalLengthM", 0.5, "material", "N-BK7", "thicknessM", 3e-3)),
                ("waveplate", O("id", "waveplate", "type", "waveplate", "material", "Quartz", "order", 0)),
                ("faraday", O("id", "faraday", "type", "faradayRotator", "material", "TGG", "lengthM", 0.01)),
                ("polarizer", O("id", "polarizer", "type", "polarizer", "material", "Calcite", "thicknessM", 0.01, "axisDeg", 0.0)),
                ("gain", O("id", "gain", "type", "gain", "medium", "Yb:YAG", "lengthM", 0.002, "inversion", O("fraction", 0.1), "spm", false, "modeRadiusM", 1e-3)),
            };
            foreach (var (id, el) in kinds)
            {
                var spec = Spec(Gauss(Lam, 80e-15, 1e-15));
                var without = Go(Sys(el), spec);
                var withEl = O(); foreach (var kv in el) withEl.Set(kv.Key, kv.Value); withEl.Set("faces", "fresnel");
                var sys = Sys(withEl);
                var inside = Compiler.Compile(sys, spec).Elements[0].Faces.Inside;
                var with = Go(sys, spec);
                double T(double w) { double n = inside.IndexAt(w), nA = Air.IndexAt(w), R = Math.Pow((n - nA) / (n + nA), 2); return (1 - R) * (1 - R); }
                Assert.Close(0, WorstRatio(with, without, T), 0, 1e-12, id + ": (1 - R)^2 per frequency");
            }
        }

        [Test(Reference = "a single layer has one order: faces and the old plate keys give the same plate", Tolerance = "1e-12")]
        public void Plate_FacesWithSingleLayer_EqualTheOldCoatingKeys()
        {
            var spec = Spec(Gauss(Lam, 40e-15, 1e-9));
            var oldKeys = Go(SysC(O("id", "p", "type", "plate", "material", "N-BK7", "thicknessM", 2e-3, "coating", "mgf2", "ghosts", true)), spec);
            var faces = Go(SysC(O("id", "p", "type", "plate", "material", "N-BK7", "thicknessM", 2e-3, "faces", O("coating", "mgf2"), "ghosts", true)), spec);
            double worst = 0, peak = oldKeys.Output.Ax.Max(a => a.Magnitude);
            for (int i = 0; i < oldKeys.Output.Grid.N; i++) worst = Math.Max(worst, (oldKeys.Output.Ax[i] - faces.Output.Ax[i]).Magnitude / peak);
            Assert.Close(0, worst, 0, 1e-12, "same output field");
        }

        [Test(Reference = "a face with fresnel: false does nothing: the output equals the element without faces bit for bit", Tolerance = "exact")]
        public void IdealFaces_LeaveTheElementUnchanged()
        {
            var spec = Spec(Gauss(Lam, 40e-15, 1e-9));
            var a = Go(Sys(O("id", "b", "type", "bulk", "material", "FusedSilica", "lengthM", 3e-3)), spec);
            var b = Go(Sys(O("id", "b", "type", "bulk", "material", "FusedSilica", "lengthM", 3e-3, "faces", O("fresnel", false))), spec);
            for (int i = 0; i < a.Output.Grid.N; i++) Assert.True(a.Output.Ax[i] == b.Output.Ax[i] && a.Output.Ay[i] == b.Output.Ay[i], "bin " + i);
        }

        // ------------------------------------------------------------------------------------------ ghosts

        [Test(Reference = "ghost level R_f R_b with R from the transfer-matrix reflection of each face seen from inside (layers reversed)", Tolerance = "1e-12")]
        public void CrystalWithArFaces_GhostLevelIsProductOfInternalReflectances()
        {
            var sys = SysC(O("id", "x", "type", "crystal", "crystal", "BBO", "lengthM", 2e-3, "interaction", O("process", "shg", "type", "I"),
                "beam", O("kind", "constant", "radiusM", 1e-3), "faces", O("front", "abs", "back", "hl"), "ghosts", true));
            var ce = Compiler.Compile(sys, Spec(Gauss(Lam, 100e-15, 1e-9))).Elements[0];
            double w = W(Lam);
            var nx = new Material { Name = "BBO x", Index = Crystals.CrystalLibrary.Get("BBO", double.NaN).Nx };
            var rf = ThinFilm.Evaluate(w, 0, Idx(nx, w), Idx(Air, w), Reversed(Layers("abs"))).Rs;
            var rb = ThinFilm.Evaluate(w, 0, Idx(nx, w), Idx(Air, w), Reversed(Layers("hl"))).Rs;
            double expected = rf.Magnitude * rf.Magnitude * rb.Magnitude * rb.Magnitude;
            Assert.Close(expected, ce.Satellites[0].Level, 1e-12, 0, "ghost level R_f R_b");
            // the absorbing stack reflects differently from its two sides: the order of the layers matters
            var rfWrong = ThinFilm.Evaluate(w, 0, Idx(nx, w), Idx(Air, w), Layers("abs")).Rs;
            Assert.Greater(Math.Abs(rfWrong.Magnitude - rf.Magnitude) / rf.Magnitude, 1e-3, "the absorbing stack is side-dependent (the test can tell the order)");
        }

        [Test(Reference = "old plate keys keep their evaluation (layers in the order given from both sides); faces reverse them for light from inside", Tolerance = "1e-12")]
        public void Plate_GhostOfAbsorbingStack_OldKeysAndFacesFollowTheirLayerOrder()
        {
            double w = W(Lam);
            var bk7 = MaterialLibrary.BuiltIn("N-BK7");
            var rb = ThinFilm.Evaluate(w, 0, Idx(bk7, w), Idx(Air, w), Layers("abs")).Rs;
            var rbRev = ThinFilm.Evaluate(w, 0, Idx(bk7, w), Idx(Air, w), Reversed(Layers("abs"))).Rs;
            var rf = ThinFilm.Evaluate(w, 0, Idx(bk7, w), Idx(Air, w), null).Rs;
            double Level(JsonObject el) => Compiler.Compile(SysC(el), Spec(Gauss(Lam, 100e-15, 1e-9))).Elements[0].Satellites[0].Level;
            double old = Level(O("id", "p", "type", "plate", "material", "N-BK7", "thicknessM", 2e-3, "coatingBack", "abs", "ghosts", true));
            double faces = Level(O("id", "p", "type", "plate", "material", "N-BK7", "thicknessM", 2e-3, "faces", O("back", "abs"), "ghosts", true));
            double Rf = rf.Magnitude * rf.Magnitude;
            Assert.Close(Rf * rb.Magnitude * rb.Magnitude, old, 1e-12, 0, "coatingBack: layers in the order given, seen from inside");
            Assert.Close(Rf * rbRev.Magnitude * rbRev.Magnitude, faces, 1e-12, 0, "faces.back: layers from the outside inward, reversed for light from inside");
        }

        // ------------------------------------------------------------------------------------------ amplifier

        [Test(Reference = "faces crossed on every pass: out / in = (T_f T_b)^passes at small signal (the face transfer commutes with linear gain)", Tolerance = "1e-10 (saturation of a 1e-15 J seed)")]
        public void Amplifier_WithFaces_ScalesBy_TfTb_ToThePowerOfThePasses()
        {
            const int passes = 3;
            JsonObject Amp(bool faces)
            {
                var o = O("id", "a", "type", "amplifier", "geometry", "multipass", "passes", passes, "medium", "Yb:YAG", "lengthM", 0.004,
                    "inversion", O("fraction", 0.0), "spm", false, "modeRadiusM", 1e-3);
                if (faces) o.Set("faces", O("front", "ar1", "back", "fresnel"));
                return o;
            }
            var spec = Spec(Gauss(Lam, 200e-15, 1e-15));
            var with = Go(SysC(Amp(true)), spec); var without = Go(SysC(Amp(false)), spec);
            var host = Compiler.Compile(SysC(Amp(true)), spec).Elements[0].Faces.Inside;
            double T(double w) { double n = host.IndexAt(w), nA = Air.IndexAt(w), R = Math.Pow((n - nA) / (n + nA), 2); return Math.Pow(0.99 * (1 - R), passes); }
            Assert.Close(0, WorstRatio(with, without, T), 0, 1e-10, "(T_f T_b)^passes per frequency");
            var loss = with.Records[0].LossJ;
            Assert.True(loss.ContainsKey("coating") && loss.ContainsKey("fresnel"), "both faces book their loss");
            Assert.Close(with.Input.TotalEnergyJ() - with.Output.TotalEnergyJ(), loss.Values.Sum(), 1e-9, 0, "the amplifier's budget closes with the face losses");
        }

        // ------------------------------------------------------------------------------------------ independent references
        // The expected values below come from ThinFilm.Evaluate with the layer lists written out explicitly for each direction
        // (outside -> inside: the layers in the order given; inside -> outside: reversed), or from closed forms (Fresnel,
        // the single-layer Airy sum, the slab round trip) -- never from the compiled faces.

        private static double Pow2(Complex z) => z.Magnitude * z.Magnitude;

        /// <summary>Power transmission of a stack listed from the outside inward, for light entering from outside (layers as given).</summary>
        private static double TIn(Material inside, List<FilmLayer> layers, double w) => Pow2(ThinFilm.Evaluate(w, 0, Idx(Air, w), Idx(inside, w), layers).Ts);
        /// <summary>The same face crossed from inside: incident medium the inside, layers reversed.</summary>
        private static double TOut(Material inside, List<FilmLayer> layers, double w) => Pow2(ThinFilm.Evaluate(w, 0, Idx(inside, w), Idx(Air, w), Reversed(layers)).Ts);

        private static Material Const(double n, double alphaPerM = 0) =>
            new Material { Name = "n=" + n, Index = new ConstantIndex(n), Attenuation = alphaPerM > 0 ? new ConstantAttenuation(alphaPerM) : null };

        [Test(Reference = "transfer-matrix (Abeles) transmission per direction with explicit layer lists: outside -> inside (front, layers as given), inside -> outside (back, reversed); ghost R_f R_b seen from inside", Tolerance = "1e-12")]
        public void Crystal_WithAsymmetricAbsorbingFaces_TransmissionAndGhostFollowTheLayerOrder()
        {
            JsonObject X(bool faces, bool ghosts)
            {
                var o = O("id", "x", "type", "crystal", "crystal", "BBO", "lengthM", 1e-3, "interaction", O("process", "shg", "type", "I"),
                    "beam", O("kind", "constant", "radiusM", 1e-3), "chi3", false, "output", "fundamental");
                if (faces) o.Set("faces", O("front", "abs", "back", "abs2"));
                if (ghosts) o.Set("ghosts", true);
                return o;
            }
            var spec = Spec(Gauss(Lam, 60e-15, 1e-18), O("grid", O("auto", false, "n", 1 << 12, "windowS", 4e-12)));
            var with = Go(SysC(X(true, false)), spec); var without = Go(SysC(X(false, false)), spec);
            var nx = new Material { Name = "BBO o", Index = Crystals.CrystalLibrary.Get("BBO", double.NaN).Nx };
            var front = Layers("abs"); var back = Layers("abs2");
            // bins above 1e-2 of the peak: the crystal's integration leaves a round-off of ~5e-14 of the peak amplitude, alternating in sign
            // from bin to bin and independent of the energy (the same at 1e-18 and 1e-21 J), which is 6e-12 of a bin at 1e-4 of the peak
            Assert.Close(0, WorstRatio(with, without, w => TIn(nx, front, w) * TOut(nx, back, w), 1e-2), 0, 1e-12, "out / in = T_f(outside -> inside) T_b(inside -> outside)");

            // the reference can tell a wrong layer order: the front stack evaluated reversed from outside, or the back stack unreversed from inside
            double w0 = W(Lam), t = TIn(nx, front, w0) * TOut(nx, back, w0);
            double wrongFront = Pow2(ThinFilm.Evaluate(w0, 0, Idx(Air, w0), Idx(nx, w0), Reversed(front)).Ts) * TOut(nx, back, w0);
            double wrongBack = TIn(nx, front, w0) * Pow2(ThinFilm.Evaluate(w0, 0, Idx(nx, w0), Idx(Air, w0), back).Ts);
            Assert.Greater(Math.Abs(wrongFront / t - 1), 1e-4, "front stack in the wrong order is distinguishable");
            Assert.Greater(Math.Abs(wrongBack / t - 1), 1e-4, "back stack in the wrong order is distinguishable");

            // reflection seen from inside: the ghost's round-trip factor r_b r_f exp(i 2 n w L / c), each r with the layers reversed
            var ce = Compiler.Compile(SysC(X(true, true)), spec).Elements[0];
            var gt = ce.Post.OfType<Optics.GhostTerm>().Single();
            var axis = new OmegaAxis(new[] { 0.98 * w0, w0, 1.02 * w0 }, 1);
            var h = gt.Evaluate(axis);
            for (int i = 0; i < 3; i++)
            {
                double w = axis.Omega[i], n = nx.IndexAt(w);
                var rf = ThinFilm.Evaluate(w, 0, Idx(nx, w), Idx(Air, w), Reversed(front)).Rs;
                var rb = ThinFilm.Evaluate(w, 0, Idx(nx, w), Idx(Air, w), Reversed(back)).Rs;
                var g = rf * rb * Complex.FromPolarCoordinates(1, 2 * n * w * 1e-3 / C);
                Assert.Close(0, (h.Xx[i] - 1 - g).Magnitude / g.Magnitude, 0, 1e-12, "ghost field factor at bin " + i);
                var rfWrong = ThinFilm.Evaluate(w, 0, Idx(nx, w), Idx(Air, w), front).Rs;
                Assert.Greater(Math.Abs(rfWrong.Magnitude / rf.Magnitude - 1), 1e-3, "R_f from inside depends on the side (absorbing stack)");
            }
        }

        [Test(Reference = "booked loss of each face = sum over the spectrum of S(w) (1 - T(w)), T from the transfer matrix; R + T + A = 1 with A > 0 for the absorbing stack", Tolerance = "1e-12")]
        public void Bulk_AbsorbingFrontFace_BooksOneMinusT_IncludingTheAbsorption()
        {
            var sys = SysC(O("id", "b", "type", "bulk", "material", "FusedSilica", "lengthM", 5e-3, "faces", O("front", "abs", "back", "fresnel")));
            var r = Go(sys, Spec(Gauss(Lam, 30e-15, 1e-9)));
            var fs = MaterialLibrary.BuiltIn("FusedSilica");
            var front = Layers("abs");
            var w = r.Input.Grid.OmegaAbsolute;
            double sum = 0, coating = 0, fresnel = 0, reflected = 0, absorbed = 0;
            for (int i = 0; i < w.Length; i++)
            {
                double s = Pow2(r.Input.Ax[i]) + Pow2(r.Input.Ay[i]);
                if (s == 0 || !(w[i] > 0)) { sum += s; continue; }
                var c = ThinFilm.Evaluate(w[i], 0, Idx(Air, w[i]), Idx(fs, w[i]), front);
                double R = Pow2(c.Rs), T = Pow2(c.Ts), A = 1 - R - T;
                double n = fs.IndexAt(w[i]), nA = Air.IndexAt(w[i]), Tb = 1 - Math.Pow((n - nA) / (n + nA), 2);
                sum += s; coating += s * (1 - T); reflected += s * R; absorbed += s * A; fresnel += s * T * (1 - Tb);
            }
            double ein = r.Input.TotalEnergyJ();
            var loss = r.Records[0].LossJ;
            Assert.Close(ein * coating / sum, loss["coating"], 1e-12, 0, "front face: E sum S (1 - T_f) / sum S");
            Assert.Close(ein * fresnel / sum, loss["fresnel"], 1e-12, 0, "back face (after the front): E sum S T_f (1 - T_b) / sum S");
            Assert.Greater(absorbed / sum, 1e-3, "the stack absorbs (A > 0)");
            Assert.Close(coating, reflected + absorbed, 1e-12, 0, "booked = reflected + absorbed (R + T + A = 1)");
            Assert.Greater(loss["coating"], ein * reflected / sum * (1 + 1e-3), "the booked loss includes the absorption, not only the reflection");
        }

        /// <summary>Closed-form ghost round trip of a slab: r_b r_f exp(i 2 n w L / c) exp(-alpha L), r from inside.</summary>
        private static Complex SlabGhost(Complex rf, Complex rb, double n, double w, double L, double alpha) =>
            rf * rb * Complex.FromPolarCoordinates(Math.Exp(-alpha * L), 2 * n * w * L / C);

        /// <summary>Bare Fresnel amplitude reflection seen from inside (n_in + i k_in against the outside), normal incidence.</summary>
        private static Complex RBare(Complex nIn, Complex nOut) => (nIn - nOut) / (nIn + nOut);

        /// <summary>Single-layer (index n1, thickness d1) reflection seen from inside, Airy sum, exp(-i w t) convention: (r01 + r12 e^{2i delta}) / (1 + r01 r12 e^{2i delta}).</summary>
        private static Complex RSingleLayer(Complex nIn, Complex n1, double d1, Complex nOut, double w)
        {
            Complex r01 = (nIn - n1) / (nIn + n1), r12 = (n1 - nOut) / (n1 + nOut), e = Complex.Exp(2 * Complex.ImaginaryOne * w * n1 * d1 / C);
            return (r01 + r12 * e) / (1 + r01 * r12 * e);
        }

        [Test(Reference = "slab ghost in closed form: r_f r_b exp(i 2 n w L / c) exp(-alpha L) (bare Fresnel or single-layer Airy reflection, exp(-i w t)); delay 2 n_g L / c", Tolerance = "1e-12 (field), 1e-9 (delay), 1e-3 (phase slope)")]
        public void Ghost_OfBareAndArSlabs_MatchesTheClosedForm_ForBulkLensGainAndCrystal()
        {
            const double alpha = 30.0;   // 1/m, power absorption
            var bbo = Crystals.CrystalLibrary.Get("BBO", double.NaN);
            var mgf2 = MaterialLibrary.BuiltIn("MgF2"); double dMg = Lam / (4 * mgf2.IndexAt(W(Lam)));
            var cases = new (string Id, JsonObject El, Material Inside, double L, double Alpha, bool Ar)[]
            {
                ("bulk, absorbing glass, bare", O("id", "b", "type", "bulk", "material", "G", "lengthM", 5e-3, "faces", "fresnel", "ghosts", true), Const(1.5, alpha), 5e-3, alpha, false),
                ("bulk, single-layer AR", O("id", "b", "type", "bulk", "material", "FusedSilica", "lengthM", 3e-3, "faces", "mgf2", "ghosts", true), MaterialLibrary.BuiltIn("FusedSilica"), 3e-3, 0, true),
                ("lens, bare", O("id", "l", "type", "lens", "focalLengthM", 0.5, "material", "N-BK7", "thicknessM", 4e-3, "faces", "fresnel", "ghosts", true), MaterialLibrary.BuiltIn("N-BK7"), 4e-3, 0, false),
                ("gain, bare", O("id", "g", "type", "gain", "medium", "Yb:YAG", "lengthM", 2e-3, "inversion", O("fraction", 0.1), "spm", false, "modeRadiusM", 1e-3, "faces", "fresnel", "ghosts", true), MaterialLibrary.BuiltIn("YAG"), 2e-3, 0, false),
                ("crystal, absorbing, bare", O("id", "x", "type", "crystal", "crystal", O("base", "BBO", "absorption", O("kind", "constant", "value", alpha)), "lengthM", 2e-3,
                    "interaction", O("process", "shg", "type", "I"), "beam", O("kind", "constant", "radiusM", 1e-3), "faces", "fresnel", "ghosts", true),
                    new Material { Name = "BBO o", Index = bbo.Nx }, 2e-3, alpha, false),
            };
            var mats = O("G", O("index", O("kind", "constant", "value", 1.5), "attenuation", O("kind", "constant", "value", alpha)));
            double w0 = W(Lam);
            foreach (var (id, el, inside, L, a, ar) in cases)
            {
                var ce = Compiler.Compile(SysCM(mats, el), Spec(Gauss(Lam, 100e-15, 1e-12))).Elements[0];
                var gt = ce.Post.OfType<Optics.GhostTerm>().Single();
                Complex G(double w)
                {
                    double n = inside.IndexAt(w);
                    var nIn = new Complex(n, a * C / (2 * w)); var nA = new Complex(Air.IndexAt(w), 0);
                    var r = ar ? RSingleLayer(nIn, Idx(mgf2, w), dMg, nA, w) : RBare(nIn, nA);
                    return SlabGhost(r, r, n, w, L, a);
                }
                var om = new[] { 0.97 * w0, 0.99 * w0, w0, 1.01 * w0, 1.03 * w0 };
                var h = gt.Evaluate(new OmegaAxis(om, 2));
                for (int i = 0; i < om.Length; i++)
                {
                    var g = G(om[i]);
                    Assert.Close(0, (h.Xx[i] - 1 - g).Magnitude / g.Magnitude, 0, 1e-12, id + ": x ghost factor at " + i);
                    Assert.Close(0, (h.Yy[i] - 1 - g).Magnitude / g.Magnitude, 0, 1e-12, id + ": y ghost factor at " + i);
                }
                // delay: 2 n_g L / c, n_g = n + w dn/dw (central difference by hand)
                double dw = 1e-4 * w0, ng = inside.IndexAt(w0) + w0 * (inside.IndexAt(w0 + dw) - inside.IndexAt(w0 - dw)) / (2 * dw);
                Assert.Close(2 * ng * L / C, gt.DelayS, 1e-9, 0, id + ": ghost delay 2 n_g L / c");
                // the phase of the ghost grows with frequency (a positive slope is a delay for exp(-i w t)) at the ghost delay
                var hs = gt.Evaluate(new OmegaAxis(new[] { w0 - 1e-6 * w0, w0, w0 + 1e-6 * w0 }, 1));
                double slope = ((hs.Xx[2] - 1) / (hs.Xx[0] - 1)).Phase / (2e-6 * w0);
                Assert.Close(gt.DelayS, slope, 1e-3, 0, id + ": d arg(g) / dw = ghost delay");
                Assert.Close(Math.Pow((G(w0)).Magnitude, 2), ce.Satellites[0].Level, 1e-12, 0, id + ": satellite level |g(w0)|^2");
            }
        }

        [Test(Reference = "Fresnel transmission (1 - R(n_o))^2 with the ordinary index (constant indices; library n_o of BBO and quartz), not the extraordinary", Tolerance = "1e-12")]
        public void Faces_OfUniaxialCrystalAndThickWaveplate_UseTheOrdinaryIndex()
        {
            double TwoFaces(double n, double w) { double nA = Air.IndexAt(w), R = Math.Pow((n - nA) / (n + nA), 2); return (1 - R) * (1 - R); }
            void Check(string id, JsonObject el, Func<double, double> no, Func<double, double> ne, JsonObject specExtra = null)
            {
                var spec = Spec(Gauss(Lam, 60e-15, 1e-18), specExtra);
                var without = Go(SysC(el), spec);
                var withEl = O(); foreach (var kv in el) withEl.Set(kv.Key, kv.Value); withEl.Set("faces", "fresnel");
                var with = Go(SysC(withEl), spec);
                Assert.Close(0, WorstRatio(with, without, w => TwoFaces(no(w), w)), 0, 1e-12, id + ": (1 - R(n_o))^2");
                double w0 = W(Lam);
                Assert.Greater(Math.Abs(TwoFaces(ne(w0), w0) / TwoFaces(no(w0), w0) - 1), 1e-3, id + ": n_e would give a different transmission");
            }
            var bbo = Crystals.CrystalLibrary.Get("BBO", double.NaN);
            Check("BBO crystal", O("id", "x", "type", "crystal", "crystal", "BBO", "lengthM", 1e-3, "interaction", O("process", "shg", "type", "I"),
                "beam", O("kind", "constant", "radiusM", 1e-3), "chi3", false, "output", "fundamental"),
                new Material { Name = "BBO o", Index = bbo.Nx }.IndexAt, new Material { Name = "BBO e", Index = bbo.Nz }.IndexAt, O("grid", O("auto", false, "n", 1 << 12, "windowS", 4e-12)));
            Check("waveplate, constant n_o = 1.6, n_e = 1.7", O("id", "w", "type", "waveplate", "indexOrdinary", O("kind", "constant", "value", 1.6),
                "indexExtraordinary", O("kind", "constant", "value", 1.7), "thicknessM", 1e-3, "axisDeg", 0.0), _ => 1.6, _ => 1.7);
            var qo = MaterialLibrary.BuiltIn("Quartz"); var qe = MaterialLibrary.BuiltIn("Quartz-e");
            Check("quartz waveplate", O("id", "w", "type", "waveplate", "material", "Quartz", "order", 0, "axisDeg", 0.0), qo.IndexAt, qe.IndexAt);
        }

        [Test(Reference = "amplifier faces per direction: forward pass T_f(outside -> inside) T_b(inside -> outside), reverse T_b(outside -> inside) T_f(inside -> outside), explicit layer lists; out / in = product over the passes at small signal", Tolerance = "1e-10 (saturation of a 1e-15 J seed)")]
        public void Amplifier_WithAsymmetricAbsorbingFaces_ForwardAndReversePassesMatchTheTransferMatrix()
        {
            var spec = Spec(Gauss(Lam, 200e-15, 1e-15));
            var host = MaterialLibrary.BuiltIn("YAG");
            var front = Layers("abs"); var back = Layers("abs2");
            double Forward(double w) => TIn(host, front, w) * TOut(host, back, w);
            double Reverse(double w) => TIn(host, back, w) * TOut(host, front, w);
            JsonObject Amp(bool faces, params object[] kv)
            {
                var o = O("id", "a", "type", "amplifier", "medium", "Yb:YAG", "lengthM", 0.004, "inversion", O("fraction", 0.0), "spm", false, "modeRadiusM", 1e-3);
                foreach (var p in O(kv)) o.Set(p.Key, p.Value);
                if (faces) o.Set("faces", O("front", "abs", "back", "abs2"));
                return o;
            }
            void Check(string id, object[] kv, int forward, int reverse, object[] kvWithout = null)
            {
                var with = Go(SysC(Amp(true, kv)), spec); var without = Go(SysC(Amp(false, kvWithout ?? kv)), spec);
                Assert.Close(0, WorstRatio(with, without, w => Math.Pow(Forward(w), forward) * Math.Pow(Reverse(w), reverse)), 0, 1e-10, id + ": product of the per-direction face transmissions");
                var loss = with.Records[0].LossJ;
                Assert.Close(0, loss.TryGetValue("numerical", out var num) ? num : 0, 0, 1e-9 * with.Input.TotalEnergyJ(), id + ": the budget closes with the face losses (no numerical remainder)");
            }
            Check("multipass, 3 passes", new object[] { "geometry", "multipass", "passes", 3 }, 2, 1);
            Check("regenerative, 2 round trips x 2 passes", new object[] { "geometry", "regenerative", "roundTrips", 2, "passesPerRoundTrip", 2 }, 2, 2);
            // auto round trips: the seed is absorbed (no inversion), so the best round trip is the first; the state after it is restored
            var auto = Go(SysC(Amp(true, "geometry", "regenerative", "roundTrips", "auto", "maxRoundTrips", 6)), spec);
            int used = (int)auto.Records[0].Values["roundTrips"];
            Assert.Equal(1, used, "auto: ejected after the first round trip (energy falls every round trip)");
            Check("regenerative, auto round trips (restored)", new object[] { "geometry", "regenerative", "roundTrips", "auto", "maxRoundTrips", 6 }, used, used,
                new object[] { "geometry", "regenerative", "roundTrips", used });

            // the reference tells the directions apart: with the reverse pass's faces in the forward order the result differs
            double w0 = W(Lam);
            double wrongReverse = Pow2(ThinFilm.Evaluate(w0, 0, Idx(Air, w0), Idx(host, w0), Reversed(back)).Ts) * Pow2(ThinFilm.Evaluate(w0, 0, Idx(host, w0), Idx(Air, w0), front).Ts);
            Assert.Greater(Math.Abs(wrongReverse / Reverse(w0) - 1), 1e-4, "a reverse pass with unreversed layers is distinguishable");
        }

        [Test(Reference = "the second harmonic generated inside leaves through the back face with T_b(2w) (transfer matrix, layers reversed, inside index n_o(2w)); with a bare front face SH(W) scales by T_f(W / 2)^2", Tolerance = "1e-12 (ideal front), 1e-6 (bare front: second order in the slope of T_f and depletion at 1e-13 J)")]
        public void Crystal_SecondHarmonic_LeavesThroughTheBackFaceWithItsTransmissionAtTwoOmega()
        {
            JsonObject X(JsonObject faces)
            {
                var o = O("id", "x", "type", "crystal", "crystal", "BBO", "lengthM", 1e-3, "interaction", O("process", "shg", "type", "I"),
                    "beam", O("kind", "constant", "radiusM", 0.2e-3), "chi3", false, "output", "sh");
                if (faces != null) o.Set("faces", faces);
                return o;
            }
            var spec = Spec(Gauss(Lam, 200e-15, 1e-13));
            var without = Go(SysC(X(null)), spec);
            var ideal = Go(SysC(X(O("front", O("fresnel", false), "back", "abs2"))), spec);
            var nx = new Material { Name = "BBO o", Index = Crystals.CrystalLibrary.Get("BBO", double.NaN).Nx };
            var back = Layers("abs2");
            Assert.Close(0, WorstRatio(ideal, without, w => TOut(nx, back, w)), 0, 1e-12, "SH out / in = T_b(2w), back face from inside");
            var bare = Go(SysC(X(O("front", "fresnel", "back", "abs2"))), spec);
            // SH(W) ~ |sum t_f(w1) t_f(W - w1) A(w1) A(W - w1)|^2 = T_f(W / 2)^2 |...|^2 to first order in the slope of the real Fresnel t_f
            double Tf(double w) { double n = nx.IndexAt(w), nA = Air.IndexAt(w); return 1 - Math.Pow((n - nA) / (n + nA), 2); }
            Assert.Close(0, WorstRatio(bare, without, w => Tf(w / 2) * Tf(w / 2) * TOut(nx, back, w)), 0, 1e-6, "bare front: SH scales by T_f(W / 2)^2 T_b(W)");
        }

        [Test(Reference = "ghosts are modelled for bulk, crystal, gain, amplifier and lens only: on a waveplate, Faraday rotator or polariser with faces the key is an unknown parameter: a warning (an error under ULTRAFAST_STRICT_OPTIONS), no ghost term", Tolerance = "exact (messages)")]
        public void Ghosts_OnWaveplateFaradayOrPolariserWithFaces_Warn()
        {
            foreach (var el in new[]
            {
                O("id", "w", "type", "waveplate", "material", "Quartz", "order", 0, "faces", "fresnel", "ghosts", true),
                O("id", "f", "type", "faradayRotator", "material", "TGG", "lengthM", 0.01, "faces", "fresnel", "ghosts", true),
                O("id", "p", "type", "polarizer", "material", "Calcite", "thicknessM", 0.01, "axisDeg", 0.0, "faces", "fresnel", "ghosts", true),
            })
            {
                var cs = Compiler.Compile(SysC(el), Spec(Gauss(Lam, 100e-15, 1e-9)));
                Assert.True(cs.Warnings.Any(m => m.Contains("ghosts")), el.GetString("type") + ": a warning names \"ghosts\": " + string.Join(" | ", cs.Warnings));
                Assert.Equal(0, cs.Elements[0].Post.OfType<Optics.GhostTerm>().Count(), el.GetString("type") + ": no ghost term");
            }
        }

        // ------------------------------------------------------------------------------------------ errors

        [Test(Reference = "an old key and faces on one face are an error naming both; contradictory or impossible faces are errors", Tolerance = "exact (messages)")]
        public void Faces_Errors_NameTheKeys()
        {
            string m;
            m = CompileError(SysC(O("id", "p", "type", "plate", "material", "N-BK7", "thicknessM", 1e-3, "coatingFront", "hl", "faces", O("front", "abs"))));
            Assert.True(m != null && m.Contains("coatingFront") && m.Contains("faces.front"), "coatingFront + faces.front: " + m);
            m = CompileError(SysC(O("id", "p", "type", "plate", "material", "N-BK7", "thicknessM", 1e-3, "coating", "hl", "faces", O("coating", "abs"))));
            Assert.True(m != null && m.Contains("\"coating\"") && m.Contains("\"faces\""), "coating + faces: " + m);
            m = CompileError(SysC(O("id", "b", "type", "bulk", "material", "YAG", "lengthM", 1e-2, "faces", O("back", "hl"), "ghosts", O("backReflectance", 1e-3))));
            Assert.True(m != null && m.Contains("ghosts.backReflectance") && m.Contains("faces.back"), "ghosts.backReflectance + faces.back: " + m);
            Assert.True(CompileError(SysC(O("id", "b", "type", "bulk", "material", "YAG", "lengthM", 1e-2, "faces", O("front", "hl"), "ghosts", O("backReflectance", 1e-3)))) == null,
                "ghosts.backReflectance with a back face that faces does not describe is allowed");
            m = CompileError(SysC(O("id", "w", "type", "waveplate", "plate", "half", "faces", "fresnel")));
            Assert.True(m != null && m.Contains("material"), "faces on a thin waveplate: " + m);
            m = CompileError(SysC(O("id", "b", "type", "bulk", "material", "YAG", "lengthM", 1e-2, "faces", O("front", O("coating", "hl", "fresnel", false)))));
            Assert.True(m != null && m.Contains("fresnel"), "coating with fresnel false: " + m);
            m = CompileError(SysC(O("id", "b", "type", "bulk", "material", "YAG", "lengthM", 1e-2, "faces", O("front", "nosuch"))));
            Assert.True(m != null && m.Contains("nosuch"), "unknown coating: " + m);
        }
    }
}
