// CoatingFaceNonlinearTests.cs -- the nonlinear coating of a face in transmission: the transmission weights (CoatingNonlinearity.TransmissionWeights,
// Physics/ThinFilmFields.cs) against independent references, and nonlinear faces in runs (faces.front / faces.back coating with "nonlinear":
// Engine/CompilerCoatingNonlinear.cs, Engine/CoatingFaceSegment.cs, Executor.RunElement, Optics/Face.cs FacePasses for the amplifier).
// References: a layer matched to both media is a slab of path L / cos theta (n2 Leff = n2 L / cos theta); a thick, nearly matched layer is a bulk
// piece (the SPM B of a bulk element of the same length and n2); the sliced transfer matrix (the phase of t from ThinFilm.Evaluate, differentiated by
// a finite difference of the index of each slice) for the weight profile, at and off the carrier; reciprocity (a uniform index change of a layer moves
// arg t by k0 dn times the integral of the weight); B = k0 n2 Leff P / A (definition of the Level 1 B-integral); energy conservation of a Kerr phase.
using System;
using System.Collections.Generic;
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
    [TestArea("Coatings: nonlinear coating of a face in transmission (faces.front / faces.back coating.nonlinear)")]
    public class CoatingFaceNonlinearTests
    {
        private const double Lam = 1030e-9, Area = 1e-8;
        private static double W0 => W(Lam);
        private static Material K(double n) => FilmStack.Constant(n);
        private static FilmLayer Layer(double n, double d) => new FilmLayer { Material = K(n), ThicknessM = d };

        /// <summary>A four-layer anti-reflection stack on glass (n 1.5) from air, listed from the incident side; and the same seen from the glass.</summary>
        private static List<FilmLayer> Ar() => new List<FilmLayer> { Layer(1.38, 187e-9), Layer(2.1, 41e-9), Layer(1.46, 52e-9), Layer(2.05, 118e-9) };
        private static List<FilmLayer> Rev(List<FilmLayer> l) { var r = new List<FilmLayer>(l); r.Reverse(); return r; }

        private static double ArgT(double w, double theta, Material inc, Material sub, List<FilmLayer> layers, bool p)
        {
            var e = ThinFilm.Evaluate(w, theta, ThinFilm.ComplexIndex(inc, w), ThinFilm.ComplexIndex(sub, w), layers);
            return (p ? e.Tp : e.Ts).Phase;
        }

        /// <summary>d arg t / dn of the layers selected by <paramref name="dn"/> (relative change per layer), central difference, divided by k0.</summary>
        private static double DArgT(double w, double theta, Material inc, Material sub, List<FilmLayer> layers, bool p, double[] dn, double h)
        {
            List<FilmLayer> With(double s) => layers.Select((l, i) => dn[i] == 0 ? l : Layer(l.Material.IndexAt(w) * (1 + s * dn[i]), l.ThicknessM)).ToList();
            double a = ArgT(w, theta, inc, sub, With(h), p), b = ArgT(w, theta, inc, sub, With(-h), p);
            double d = a - b; while (d > Math.PI) d -= 2 * Math.PI; while (d < -Math.PI) d += 2 * Math.PI;
            return d / (2 * h) / (w / C);
        }

        // ------------------------------------------------------------------------------------------ the weights

        [Test(Category = "coatings", Reference = "a layer matched to the incident medium and the substrate is a slab: n2 Leff = n2 L / cos theta (the beam's path through the layer), theta the angle in the layer; s and p at 0 and 45 deg; and at every frequency of an axis", Tolerance = "1e-12")]
        public void MatchedLayer_N2Leff_IsN2LOverCosTheta_SAndP()
        {
            double n = 1.5, L = 300e-9, n2 = 3e-20;
            var layers = new List<FilmLayer> { Layer(n, L) };
            var axis = new[] { 0.8 * W0, W0, 1.2 * W0 };
            foreach (var deg in new[] { 0.0, 45.0 })
                foreach (var p in new[] { false, true })
                {
                    double th = deg * Math.PI / 180;
                    var w = CoatingNonlinearity.TransmissionWeights(K(n), K(n), layers, new[] { n2 }, th, p, W0, axis);
                    string what = (p ? "p" : "s") + " at " + deg + " deg";
                    Assert.Close(n2 * L / Math.Cos(th), w.N2LeffAtCarrier, 1e-12, 0, what + ": n2 Leff");
                    Assert.Close(L / Math.Cos(th), w.LayerPathM[0], 1e-12, 0, what + ": path");
                    Assert.Close(1.0, w.TransmittanceAtCarrier, 1e-12, 0, what + ": T = 1");
                    foreach (var v in w.N2LeffM3PerW) Assert.Close(n2 * L / Math.Cos(th), v, 1e-12, 0, what + ": n2 Leff(omega)");
                }
        }

        [Test(Category = "coatings", Reference = "a thick layer nearly matched to both media (n = n_in (1 + 1e-4), 1 mm) is a bulk piece: n2 Leff_T = n2 L, and k0 n2 Leff_T P / A = the SPM B-integral of a bulk element of the same length and n2 (dispersionless material, no self-steepening)", Tolerance = "1e-6")]
        public void ThickBareLayer_IsTheBulkSpmOfTheSameLength()
        {
            double nIn = 1.45, n = nIn * (1 + 1e-4), L = 1e-3, n2 = 2.5e-20;
            var w = CoatingNonlinearity.TransmissionWeights(K(nIn), K(nIn), new List<FilmLayer> { Layer(n, L) }, new[] { n2 }, 0, false, W0, new[] { W0 });
            Assert.Close(n2 * L, w.N2LeffAtCarrier, 1e-6, 0, "n2 Leff_T = n2 L");
            // the bulk element: B = k0 n2 L P / A from the solver
            double area = 1e-8, pk = 5e5;
            var sys = SystemDescription.FromJson(O("format", "ultrafast-system", "version", 2, "name", "bulk", "materials", O("g", FlatMaterial(n2, nIn)),
                "elements", A(O("id", "b", "type", "bulk", "material", "g", "lengthM", L, "beam", O("kind", "constant", "areaM2", area), "selfSteepening", false))));
            var r = Go(sys, Spec(O("shape", "gaussian", "centerWavelengthM", Lam, "durationFwhmS", 100e-15, "peakPowerW", pk), O("grid", O("auto", false, "n", 2048, "windowS", 4e-12), "physics", O("raman", false), "stepper", O("tolerance", 1e-12))));
            double peak = PulseMetrics.TemporalPower(r.Input).Max();
            Assert.Close(r.Records[0].BIntegralRad, r.Input.Grid.ReportOmega / C * w.N2LeffAtCarrier * peak / area, 1e-6, 0, "B of the thick layer = B of the bulk element");
        }

        [Test(Category = "coatings", Reference = "reciprocity: a uniform index change dn of one layer moves arg t by k0 dn int w_T dz; central finite difference of arg t from ThinFilm.Evaluate (h = 1e-6 relative), every layer of an anti-reflection stack, from the front (air -> glass) and the back (glass -> air, layers reversed), s and p at 0 and 45 deg", Tolerance = "1e-9 relative to the largest layer path")]
        public void UniformIndexChange_MovesArgT_ByTheWeightIntegral_FrontAndBack()
        {
            var air = K(1.0); var glass = K(1.5);
            foreach (var back in new[] { false, true })
                foreach (var deg in new[] { 0.0, 45.0 })
                    foreach (var p in new[] { false, true })
                    {
                        var layers = back ? Rev(Ar()) : Ar(); var inc = back ? glass : air; var sub = back ? air : glass;
                        double th = (back ? 25.0 : deg) * Math.PI / 180;   // from the glass, 25 deg stays below the critical angle
                        if (back && deg == 0) th = 0;
                        var w = CoatingNonlinearity.TransmissionWeights(inc, sub, layers, new double[layers.Count], th, p, W0, new[] { W0 });
                        double scale = w.LayerPathM.Max(Math.Abs);
                        for (int l = 0; l < layers.Count; l++)
                        {
                            var dn = new double[layers.Count]; dn[l] = 1;
                            double fd = DArgT(W0, th, inc, sub, layers, p, dn, 1e-6) / layers[l].Material.IndexAt(W0);
                            Assert.Close(fd, w.LayerPathM[l], 0, 1e-9 * scale, (back ? "back" : "front") + ", " + (p ? "p" : "s") + " at " + (th * 180 / Math.PI).ToString("G3") + " deg, layer " + l);
                        }
                    }
        }

        /// <summary>Each layer cut into <paramref name="m"/> slices of equal thickness.</summary>
        private static List<FilmLayer> Sliced(List<FilmLayer> l, int m) =>
            l.SelectMany(x => Enumerable.Range(0, m).Select(_ => new FilmLayer { Material = x.Material, ThicknessM = x.ThicknessM / m })).ToList();

        [Test(Category = "coatings", Reference = "sliced transfer matrix: every layer of an anti-reflection stack cut into 40 slices; the index of each slice raised by 1e-6 (relative) in turn, d arg t from ThinFilm.Evaluate = k0 dn times that slice's weight integral; and with every slice raised by eta(z_k, omega_c) (the carrier's local intensity at its centre, 200 slices per layer) the change of arg t at omega = k0 h n2 Leff_T(omega) / n2; air -> glass at 0 and 45 deg, s and p (the slice weights; the n2 Leff comparison without p at 45 deg, where the Kerr index is a tensor); at the carrier and at 0.85 and 1.15 of it", Tolerance = "2e-4 of the largest value")]
        public void SlicedTransferMatrix_GivesTheWeightProfile_AtAndOffTheCarrier()
        {
            var air = K(1.0); var glass = K(1.5);
            var ar = Ar();
            foreach (var deg in new[] { 0.0, 45.0 })
                foreach (var p in new[] { false, true })
                {
                    double th = deg * Math.PI / 180;
                    string what = (p ? "p" : "s") + " at " + deg + " deg";
                    // the profile: one slice at a time, at three frequencies
                    var sl = Sliced(ar, 40);
                    foreach (var f in new[] { 1.0, 0.85, 1.15 })
                    {
                        double w = f * W0;
                        var wt = CoatingNonlinearity.TransmissionWeights(air, glass, sl, new double[sl.Count], th, p, w, new[] { w });
                        double scale = wt.LayerPathM.Max(Math.Abs), worst = 0;
                        for (int k = 0; k < sl.Count; k++)
                        {
                            var dn = new double[sl.Count]; dn[k] = 1;
                            double fd = DArgT(w, th, air, glass, sl, p, dn, 1e-6) / sl[k].Material.IndexAt(w);
                            worst = Math.Max(worst, Math.Abs(fd - wt.LayerPathM[k]) / scale);
                        }
                        Console.WriteLine("    " + what + ", omega / omega_c = " + f + ": largest slice difference " + worst.ToString("E2") + " of the largest slice weight");
                        Assert.Less(worst, 2e-4, what + ", omega / omega_c = " + f + ": slice weights");
                    }
                    // n2 Leff(omega) off the carrier: eta from the carrier's forward field at the slice centres, one finite difference. p light at oblique
                    // incidence is a permittivity tensor, not a scalar index: CoatingJonesTests.FirstOrder_InTransmission_EqualsTheBerremanTransferMatrix
                    if (p && deg != 0) continue;
                    var fine = Sliced(ar, 200);
                    var sc = ThinFilmFields.Solve(air, glass, fine, W0, Math.Sin(th), p);
                    double s0 = p ? Math.Cos(th) : 1;
                    var eta = fine.Select((x, k) => sc.Layers[k].N / 1.0 * s0 * s0 * sc.Layers[k].IntensityAt(x.ThicknessM / 2)).ToArray();
                    double n2 = 1e-20;
                    var nw = CoatingNonlinearity.TransmissionWeights(air, glass, ar, Enumerable.Repeat(n2, ar.Count).ToArray(), th, p, W0, new[] { 0.85 * W0, W0, 1.15 * W0 });
                    double big = nw.N2LeffM3PerW.Max(Math.Abs);
                    for (int i = 0; i < 3; i++)
                    {
                        double w = (0.85 + 0.15 * i) * W0;
                        var rel = eta.Select((e, k) => e / fine[k].Material.IndexAt(w)).ToArray();
                        double fd = DArgT(w, th, air, glass, fine, p, rel, 1e-6) * n2;
                        Console.WriteLine("    " + what + ", n2 Leff(" + (0.85 + 0.15 * i) + " omega_c): weights " + nw.N2LeffM3PerW[i].ToString("G6") + ", sliced " + fd.ToString("G6"));
                        Assert.Close(fd, nw.N2LeffM3PerW[i], 0, 2e-4 * big, what + ": n2 Leff_T at " + (0.85 + 0.15 * i) + " omega_c");
                    }
                }
        }
    
        // ------------------------------------------------------------------------------------------ nonlinear faces in runs
        // A bulk piece of a dispersionless glass (n 1.45, n2 0: linear inside) with the anti-reflection stack above on a face, its layers named A B C D
        // from the outside inward, n2 per name; the outside medium is the catalogue Air.
        private static readonly double[] ArN2 = { 2e-20, 7e-19, 0, 5e-19 };
        private static JsonObject ArNl(JsonObject nonlinear)
        {
            var l = Ar(); string[] nm = { "A", "B", "C", "D" };
            var c = O("kind", "stack", "layers", new JsonArray(l.Select((x, i) => (JsonValue)O("n", x.Material.IndexAt(W0), "name", nm[i], "thicknessM", x.ThicknessM)).ToArray()));
            if (nonlinear != null) c.Set("nonlinear", nonlinear);
            return c;
        }
        /// <summary>The nonlinear spec; self-steepening off where a test checks energy (self-steepening keeps the photon number, not the energy).</summary>
        private static JsonObject Nl(JsonObject carriers = null, bool ss = false) { var o = O("n2M2PerW", O("A", 2e-20, "B", 7e-19, "D", 5e-19), "areaM2", Area, "selfSteepening", ss); if (carriers != null) o.Set("carriers", carriers); return o; }
        private static JsonObject Level1Carriers() => O("material", "B", "order", 3, "sigmaK", 3e-40, "neutralDensityM3", 2e28, "effectiveMass", 0.5, "collisionTimeS", 1e-15, "model", "level1");
        private static Material Air => MaterialLibrary.BuiltIn("Air");
        private static Material Glass => K(1.45);

        private static SystemDescription FaceSys(JsonObject faces, string topology = null, double lengthM = 1e-3)
        {
            var b = O("id", "b", "type", "bulk", "material", "g", "lengthM", lengthM);
            if (faces != null) b.Set("faces", faces);
            if (topology != null) b.Set("next", "end");
            var s = SystemDescription.FromJson(O("format", "ultrafast-system", "version", 2, "name", "nonlinear faces", "materials", O("g", FlatMaterial(0, 1.45)), "elements", A(b)));
            if (topology != null) s.Topology = topology;
            return s;
        }
        private static RunSpec FaceRun(double peakW, bool s = false, double fwhm = 100e-15, JsonObject extra = null)
        {
            var pulse = O("shape", "gaussian", "centerWavelengthM", Lam, "durationFwhmS", fwhm, "peakPowerW", peakW);
            if (s) pulse.Set("polarization", O("angleDeg", 90.0));
            var e = O("grid", O("auto", false, "n", 4096, "windowS", 8e-12), "physics", O("raman", false), "stepper", O("tolerance", 1e-12));
            if (extra != null) foreach (var kv in extra) e.Set(kv.Key, kv.Value);
            return Spec(pulse, e);
        }
        /// <summary>n2 Leff (m^3/W) of the stack in transmission at the carrier, solved here on explicit layers: the front face from the air, or the back
        /// face from the glass (layers reversed).</summary>
        private static double FaceN2Leff(bool back, double thetaRad, bool p)
        {
            var l = Ar(); var n2 = (double[])ArN2.Clone();
            if (back) { l = Rev(l); Array.Reverse(n2); }
            return CoatingNonlinearity.TransmissionWeights(back ? Glass : Air, back ? Air : Glass, l, n2, thetaRad, p, W0, new[] { W0 }).N2LeffAtCarrier;
        }
        private static double LossClosure(RunResult r) => Math.Abs(r.Input.TotalEnergyJ() - r.Output.TotalEnergyJ() - r.Records.Sum(x => x.LossJ.Values.Sum())) / r.Input.TotalEnergyJ();
        private static double MaxRel(Complex[] a, Complex[] b) { double m = a.Max(z => z.Magnitude), d = 0; for (int i = 0; i < a.Length; i++) d = Math.Max(d, (a[i] - b[i]).Magnitude); return d / m; }

        [Test(Category = "coatings", Reference = "definition of the Level 1 B-integral: B = k0 n2 Leff_T P_peak / A in the element's record, n2 Leff_T from CoatingNonlinearity.TransmissionWeights on explicit layers solved here: the front face (from the air) and the back face (from the glass, layers reversed; the front face ideal and the glass dispersionless, so the peak power at the back face is the input's), at normal incidence and with both faces tilted 45 deg, s and p; a lossless Kerr coating books no absorption and the loss budget closes", Tolerance = "B 1e-10; budget 1e-12")]
        public void FaceB_IsK0N2LeffPOverArea_FrontAndBack_SAndP()
        {
            double p0 = 0.2 * Area / (W0 / C * FaceN2Leff(false, 0, false));
            foreach (var tilt in new[] { 0.0, 45.0 })
                foreach (var sPol in new[] { false, true })
                    foreach (var back in new[] { false, true })
                    {
                        if (tilt == 0 && sPol) continue;   // s = p at normal incidence
                        JsonObject F(bool nl) { var f = nl ? O("coating", ArNl(Nl())) : O("fresnel", false); if (tilt != 0) f.Set("tiltDeg", tilt); return f; }
                        var faces = O("front", F(!back), "back", F(back));
                        var r = Go(FaceSys(faces), FaceRun(p0, sPol));
                        double th = tilt * Math.PI / 180;
                        if (back) th = Math.Asin(Air.IndexAt(W0) * Math.Sin(th) / 1.45);
                        double pk = PulseMetrics.TemporalPower(r.Input).Max();
                        double expected = W0 / C * FaceN2Leff(back, th, !sPol) * pk / Area;
                        string what = (back ? "back" : "front") + " face, " + (sPol ? "s" : "p") + ", tilt " + tilt + " deg";
                        Console.WriteLine("    " + what + ": B = " + r.Records[0].BIntegralRad.ToString("G6"));
                        Assert.Close(expected, r.Records[0].BIntegralRad, 1e-10, 0, what + ": B");
                        Assert.Close(0, LossClosure(r), 0, 1e-12, what + ": loss budget closes");
                        Assert.Close(0, r.Records[0].LossJ.TryGetValue("absorption", out var ab) ? ab : 0, 0, 1e-12 * r.Input.TotalEnergyJ(), what + ": a Kerr phase absorbs nothing");
                    }
        }

        [Test(Category = "coatings", Reference = "energy accounting: Level 1 free carriers in layer B of the front face absorb energy, booked as \"absorption\"; input - output = the booked losses", Tolerance = "1e-12 of the input energy")]
        public void LevelOneCarriers_OnAFace_CloseTheLossBudget()
        {
            double p0 = 0.12 * Area / (W0 / C * FaceN2Leff(false, 0, false));
            var r = Go(FaceSys(O("front", O("coating", ArNl(Nl(Level1Carriers()))), "back", "fresnel")), FaceRun(p0));
            double ab = r.Records[0].LossJ.TryGetValue("absorption", out var a) ? a : 0;
            Console.WriteLine("    absorbed " + (ab / r.Input.TotalEnergyJ()).ToString("E3") + " of the input; closure " + LossClosure(r).ToString("E2"));
            Assert.Greater(ab, 1e-9 * r.Input.TotalEnergyJ(), "the carriers absorb");
            Assert.Close(0, LossClosure(r), 0, 1e-12, "loss budget closes");
            Assert.True(r.Records[0].Values.ContainsKey("peakCarrierDensityM3"), "carrier density reported");
        }

        [Test(Category = "coatings", Reference = "no nonlinearity, no change: n2M2PerW 0 (no carriers) gives the linear face bit for bit, with no segment and a warning naming the reason; no \"nonlinear\" likewise; catalogue layers without n2 are named in the warning", Tolerance = "exact")]
        public void ZeroN2_OrNoNonlinear_IsTheLinearFaceBitForBit()
        {
            double p0 = 1e9;
            var lin = Go(FaceSys(O("front", O("coating", ArNl(null)), "back", O("coating", ArNl(null)))), FaceRun(p0));
            var zero = Go(FaceSys(O("front", O("coating", ArNl(O("n2M2PerW", 0.0, "areaM2", Area))), "back", O("coating", ArNl(null)))), FaceRun(p0));
            for (int i = 0; i < lin.Output.Grid.N; i++) Assert.True(lin.Output.Ax[i] == zero.Output.Ax[i] && lin.Output.Ay[i] == zero.Output.Ay[i], "bin " + i);
            Assert.Equal(0, zero.Compiled.Elements[0].FaceSegments.Count, "no segment");
            Assert.True(zero.Warnings.Any(w => w.Contains("faces.front.coating.nonlinear") && w.Contains("linear")), "a warning: " + string.Join(" | ", zero.Warnings));
            // layers without an n2 (no n2M2PerW, material n2 0): named
            var cat = O("kind", "stack", "layers", A(O("n", 1.38, "thicknessM", 187e-9)), "nonlinear", O("areaM2", Area));
            var rc = Go(FaceSys(O("front", O("coating", cat))), FaceRun(p0));
            Assert.True(rc.Warnings.Any(w => w.Contains("no n2 for") && w.Contains("n=1.38")), "the layer without n2 is named: " + string.Join(" | ", rc.Warnings));
        }

        [Test(Category = "coatings", Reference = "consistency: the same face in a sequential and in a branched system (one element ending on the output) gives the same field and B", Tolerance = "1e-12 of the peak field")]
        public void Branched_EqualsSequential()
        {
            double p0 = 0.3 * Area / (W0 / C * FaceN2Leff(false, 0, false));
            var faces = O("front", O("coating", ArNl(Nl())), "back", O("coating", ArNl(Nl())));
            var seq = Go(FaceSys(faces), FaceRun(p0));
            var br = Go(FaceSys(faces, SystemGraph.Branched), FaceRun(p0));
            Assert.Greater(seq.Records[0].BIntegralRad, 0.3, "both faces add their B");
            Assert.Less(MaxRel(seq.Output.Ax, br.Output.Ax), 1e-12, "the same field");
            Assert.Close(seq.Records[0].BIntegralRad, br.Records.First(x => x.Id == "b").BIntegralRad, 1e-12, 0, "the same B");
        }

        [Test(Category = "coatings", Reference = "the Kerr segment of a face with -n2 Leff(omega) undoes the segment with +n2 Leff(omega) (dispersionless, energy-conserving); backward propagation of the whole element (front and back face, the back face undone in Post) recovers the input energy and bandwidth", Tolerance = "1e-9 of the peak field (segment); whole element: 1e-6 in energy, 1e-4 in rms width")]
        public void BackwardKerr_RoundTrip_RecoversTheField()
        {
            double p0 = 1.0 * Area / (W0 / C * FaceN2Leff(false, 0, false));
            var sys = FaceSys(O("front", O("coating", ArNl(Nl())), "back", O("coating", ArNl(Nl()))));
            var spec = FaceRun(p0);
            var cr = Compiler.Compile(sys, spec);
            Assert.Equal(2, cr.Elements[0].FaceSegments.Count, "two face segments");
            Assert.True(cr.Elements[0].FaceSegments.Any(x => x.InPost) && cr.Elements[0].FaceSegments.Any(x => !x.InPost), "one in Pre, one in Post");
            var seg = cr.Elements[0].FaceSegments.First(x => !x.InPost).Segment;
            var host = seg.Host(new Dictionary<string, double>(), new List<string>(), new List<string>());
            var ctx = new ActiveContext { Run = cr };
            var q = seg.Execute(ctx, cr.Input, host, out _);
            var back = seg.Invert(q, host, ctx);
            Assert.Greater(MaxRel(cr.Input.Ax, q.Ax), 0.1, "the forward segment changed the field");
            Assert.Less(MaxRel(cr.Input.Ax, back.Ax), 1e-9, "segment round trip");
            var fw = Go(sys, spec);
            var bspec = O("format", "ultrafast-run");
            bspec.Set("pulse", UltrafastEngine.Plugins.Fitting.BackwardPropagation.PulseJson(fw.Output, "end"));
            bspec.Set("backward", O("regularization", 1e-14));
            bspec.Set("grid", O("auto", false, "n", fw.Output.Grid.N, "windowS", fw.Output.Grid.N * fw.Output.Grid.DTime));
            bspec.Set("stepper", O("tolerance", 1e-12)); bspec.Set("physics", O("raman", false));
            var bw = Go(sys, RunSpec.FromJson(bspec));
            Assert.True(bw.Records[0].Notes.Any(n => n.Contains("nonlinear coating: Kerr phase undone")), "the backward record names the face coatings");
            double dE = Math.Abs(bw.Input.TotalEnergyJ() / fw.Input.TotalEnergyJ() - 1), dW = Math.Abs(RmsSpectralWidth(bw.Input) / RmsSpectralWidth(fw.Input) - 1);
            Console.WriteLine("    whole element: energy " + dE.ToString("E2") + ", rms width " + dW.ToString("E2") + " (forward broadening " + (RmsSpectralWidth(fw.Output) / RmsSpectralWidth(fw.Input)).ToString("G4") + ")");
            Assert.Greater(RmsSpectralWidth(fw.Output) / RmsSpectralWidth(fw.Input), 1.2, "the faces broadened the spectrum");
            Assert.Less(dE, 1e-6, "input energy recovered");
            Assert.Less(dW, 1e-4, "input bandwidth recovered");
        }

        [Test(Category = "coatings", Reference = "the grid planner counts a nonlinear face: its B estimate is k0 n2 Leff_T P / A (p polarisation at a 45 deg face uses the p weight), and the auto grid's spectral span grows over the linear face's", Tolerance = "1e-9 (estimate)")]
        public void GridPlanner_IncludesTheFaceB()
        {
            double p0 = 10.0 * Area / (W0 / C * FaceN2Leff(false, 0, false));
            JsonObject F(bool nl) => O("front", O("coating", ArNl(nl ? Nl() : null), "tiltDeg", 45.0), "back", O("fresnel", false, "tiltDeg", 45.0));
            var auto = O("grid", O("auto", true), "physics", O("raman", false));
            var pulse = O("shape", "gaussian", "centerWavelengthM", Lam, "durationFwhmS", 100e-15, "peakPowerW", p0);
            var cn = Compiler.Compile(FaceSys(F(true)), Spec(pulse, auto));
            var cl = Compiler.Compile(FaceSys(F(false)), Spec(pulse, auto));
            double pk = PulseMetrics.TemporalPower(cn.Input).Max();
            Assert.Close(W0 / C * FaceN2Leff(false, Math.PI / 4, true) * pk / Area, cn.BIntegralEstimateRad, 1e-9, 0, "B estimate (p at 45 deg)");
            Assert.Close(0, cl.BIntegralEstimateRad, 0, 0, "no B for the linear face");
            double Span(CompiledRun c) => c.Grid.N * c.Grid.DOmega;
            Console.WriteLine("    spectral span " + Span(cl).ToString("G4") + " -> " + Span(cn).ToString("G4") + " rad/s (N " + cl.Grid.N + " -> " + cn.Grid.N + ")");
            Assert.Greater(Span(cn), Span(cl), "the nonlinear face widens the grid");
        }

        [Test(Category = "coatings", Reference = "one lossless stack in reflection (mirror) and in transmission (face): the Kerr segments are phase-only (their output energy = input energy) and after them the linear parts are r(omega) and t(omega) of the same stack with |r|^2 + |t|^2 = 1 at every bin: the output spectrum over the segment's spectrum is R(omega) for the mirror and T(omega) for the face", Tolerance = "1e-12")]
        public void MirrorAndFace_OfOneStack_KerrPhaseOnly_RPlusTIsOne()
        {
            double p0 = 0.3 * Area / (W0 / C * FaceN2Leff(false, 0, false));
            var mats = O("g", FlatMaterial(0, 1.45));
            var mirror = SystemDescription.FromJson(O("format", "ultrafast-system", "version", 2, "name", "m", "materials", mats,
                "elements", A(O("id", "m", "type", "mirror", "before", "Air", "after", "g", "coating", ArNl(Nl())))));
            var spec = FaceRun(p0);
            var face = FaceSys(O("front", O("coating", ArNl(Nl())), "back", O("fresnel", false)));
            var om = Compiler.Compile(face, spec).Input.Grid.OmegaAbsolute;
            double worst = 0;
            foreach (var (sys, refl) in new[] { (mirror, true), (face, false) })
            {
                var cr = Compiler.Compile(sys, spec);
                var seg = cr.Elements[0].FaceSegments[0].Segment;
                var q = seg.Execute(new ActiveContext { Run = cr }, cr.Input, seg.Host(new Dictionary<string, double>(), new List<string>(), new List<string>()), out _);
                Assert.Close(cr.Input.TotalEnergyJ(), q.TotalEnergyJ(), 1e-12, 0, (refl ? "mirror" : "face") + ": the Kerr segment keeps the energy");
                var r = Go(sys, spec);
                double pk = q.Ax.Max(z => z.Magnitude * z.Magnitude);
                for (int i = 0; i < om.Length; i++)
                {
                    double si = q.Ax[i].Magnitude * q.Ax[i].Magnitude; if (si < 1e-6 * pk) continue;
                    var e = ThinFilm.Evaluate(om[i], 0, ThinFilm.ComplexIndex(Air, om[i]), ThinFilm.ComplexIndex(Glass, om[i]), Ar());
                    double R = e.Rs.Magnitude * e.Rs.Magnitude, T = e.Ts.Magnitude * e.Ts.Magnitude;
                    worst = Math.Max(worst, Math.Abs(R + T - 1));
                    double ratio = r.Output.Ax[i].Magnitude * r.Output.Ax[i].Magnitude / si;
                    Assert.Close(refl ? R : T, ratio, 1e-10, 1e-12, (refl ? "mirror: R" : "face: T") + " at bin " + i);
                }
            }
            Assert.Less(worst, 1e-12, "|r|^2 + |t|^2 = 1 (lossless stack)");
        }

        [Test(Category = "coatings", Reference = "cache identity: one RunSpec object run on two systems whose glass of the same name has a different index (1.45 and 1.60) gives each system its own face weights: B = k0 n2 Leff_T P / A of each substrate, as a fresh run", Tolerance = "1e-12")]
        public void ChangedIndexModel_UnderTheSameName_DoesNotReuseTheWeights()
        {
            double p0 = 0.2 * Area / (W0 / C * FaceN2Leff(false, 0, false));
            var spec = FaceRun(p0);
            SystemDescription S(double n) => SystemDescription.FromJson(O("format", "ultrafast-system", "version", 2, "name", "f", "materials", O("g", FlatMaterial(0, n)),
                "elements", A(O("id", "b", "type", "bulk", "material", "g", "lengthM", 1e-3, "faces", O("front", O("coating", ArNl(Nl())), "back", O("fresnel", false))))));
            var a = Go(S(1.45), spec); var b = Go(S(1.60), spec);
            var bFresh = Go(S(1.60), FaceRun(p0));
            Assert.Greater(Math.Abs(a.Records[0].BIntegralRad / b.Records[0].BIntegralRad - 1), 1e-3, "the two substrates give different B");
            Assert.Close(bFresh.Records[0].BIntegralRad, b.Records[0].BIntegralRad, 1e-12, 0, "the second system is not served the first one's weights");
        }

        [Test(Category = "coatings", Reference = "an amplifier crosses its faces on every pass: at zero inversion (Nd:YAG at 1064 nm, transparent unpumped), 3 passes, a nonlinear front face (forward passes cross it from outside, the reverse pass from inside) and an ideal back face, B = 2 k0 n2 Leff_T(outside) P / A + k0 n2 Leff_T(inside) P / A with n2 Leff_T solved here (the gain medium's host index at the carrier as the inside); the budget closes", Tolerance = "1e-5 (the peak power changes between crossings: the face's Kerr chirp meets the host's dispersion, first order in B, 2e-6 at B = 1e-3 per crossing; the anti-reflection residual and the dispersion alone below 1e-6); budget 1e-9")]
        public void Amplifier_FaceB_AddsOverThePasses()
        {
            const double lam = 1064e-9; double w0 = W(lam);
            JsonObject Amp(bool nl)
            {
                var o = O("id", "a", "type", "amplifier", "geometry", "multipass", "passes", 3, "medium", "Nd:YAG", "lengthM", 0.004, "inversion", O("fraction", 0.0), "spm", false, "modeRadiusM", 1e-3);
                var cr0 = Compiler.Compile(Sys(O("id", "a", "type", "amplifier", "geometry", "multipass", "passes", 3, "medium", "Nd:YAG", "lengthM", 0.004, "inversion", O("fraction", 0.0), "spm", false, "modeRadiusM", 1e-3, "faces", "fresnel")),
                    Spec(Gauss(lam, 1e-12, 1e-9)));
                double nh = cr0.Elements[0].Faces.Inside.IndexAt(w0), nA = Air.IndexAt(w0), nAr = Math.Sqrt(nh * nA);
                var coat = O("kind", "stack", "layers", A(O("n", nAr, "name", "Q", "thicknessM", lam / (4 * nAr))));
                if (nl) coat.Set("nonlinear", O("n2M2PerW", 3e-19, "areaM2", Area));
                o.Set("faces", O("front", O("coating", coat), "back", O("fresnel", false)));
                return o;
            }
            var probe = Compiler.Compile(Sys(Amp(true)), Spec(Gauss(lam, 1e-12, 1e-9)));
            var host = probe.Elements[0].Faces.Inside;
            double nhc = host.IndexAt(w0), nAc = Air.IndexAt(w0), nQ = Math.Sqrt(nhc * nAc);
            var layer = new List<FilmLayer> { Layer(nQ, lam / (4 * nQ)) };
            double pk0 = 0.001 * Area / (w0 / C * CoatingNonlinearity.TransmissionWeights(Air, host, layer, new[] { 3e-19 }, 0, false, w0, new[] { w0 }).N2LeffAtCarrier);
            var spec = Spec(O("shape", "gaussian", "centerWavelengthM", lam, "durationFwhmS", 1e-12, "peakPowerW", pk0), O("grid", O("auto", false, "n", 4096, "windowS", 40e-12), "physics", O("raman", false)));
            var r = Go(Sys(Amp(true)), spec);
            // the weights at the run's reported carrier (the grid's carrier, 1e-4 from 1064 nm on this grid)
            double wr = r.Input.Grid.ReportOmega;
            double nOut = CoatingNonlinearity.TransmissionWeights(Air, host, layer, new[] { 3e-19 }, 0, false, wr, new[] { wr }).N2LeffAtCarrier;
            double nIn = CoatingNonlinearity.TransmissionWeights(host, Air, layer, new[] { 3e-19 }, 0, false, wr, new[] { wr }).N2LeffAtCarrier;
            double pk = PulseMetrics.TemporalPower(r.Input).Max();
            double expected = wr / C * (2 * nOut + nIn) * pk / Area;
            Console.WriteLine("    gain " + r.Records[0].Values["gain"].ToString("G8") + "; B = " + r.Records[0].BIntegralRad.ToString("G8") + ", expected " + expected.ToString("G8"));
            Assert.Close(1.0, r.Records[0].Values["gain"], 1e-4, 0, "transparent at zero inversion");
            Assert.Close(expected, r.Records[0].BIntegralRad, 1e-5, 0, "B over the passes");
            Assert.Close(0, LossClosure(r), 0, 1e-9, "budget closes");
            var lin = Go(Sys(Amp(false)), spec);
            Assert.Close(0, lin.Records[0].BIntegralRad, 0, 0, "the linear face adds no B");
        }
    }
}
