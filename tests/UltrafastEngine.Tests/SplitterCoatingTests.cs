// SplitterCoatingTests.cs -- a coating stack on the splitters (beamSplitter, polarizingSplitter, dichroic, leakMirror: Engine/CompilerSplitterCoating.cs,
// BeamSplitterElement's complex coefficients in Engine/MultiPort.cs) and on a chirpedMirror (BounceCoating).
// References: energy conservation and the Stokes relations of a lossless stack (|r|^2 + |t|^2 = 1, t' = t, r' = -r* t / t*; Born & Wolf, Principles of
// Optics, 7th ed., sec. 1.6); R + T + A = 1 with A from the loss budget; the transfer matrix itself (ThinFilm.Evaluate) for the port coefficients and the
// group delay of the dichroic's reflection; a lossless Mach-Zehnder of two stack splitters keeps the energy (unitarity of the 2x2 matrix with r');
// the parametric splitters' coefficients sqrt(R), sqrt(1 - R) exactly (they are unchanged); the closed-form group delay of a single layer (its
// absolute sign: a positive d arg r / d omega delays the pulse); r_x = r_y at normal incidence; the critical angle on the substrate side; the Stokes
// relations' lossless condition; the GDD of a stack feature narrower than 1e-3 omega.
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
    [TestArea("Branched systems: splitters and chirped mirrors with a coating stack")]
    public class SplitterCoatingTests
    {
        private const double Lam = 1030e-9;
        private static double W0 => W(Lam);
        private static Material K(double n, double k = 0) => FilmStack.Constant(n, k);
        /// <summary>The incident medium of the elements (catalogue Air, the default "medium").</summary>
        private static Complex NAir(double w) => ThinFilm.ComplexIndex(MaterialLibrary.BuiltIn("Air"), w);

        /// <summary>A partial reflector at 45 deg: four layers of unequal thickness (an asymmetric stack, so r' differs from -r), k on layer 2 when lossy.</summary>
        private static JsonObject Stack(double k = 0) => O("kind", "stack", "layers", A(O("n", 2.1, "thicknessM", 140e-9), O("n", 1.45, "k", k, "thicknessM", 190e-9), O("n", 2.1, "thicknessM", 95e-9), O("n", 1.45, "thicknessM", 60e-9)));
        private static List<FilmLayer> Layers(double k = 0) => new List<FilmLayer>
        {
            new FilmLayer { Material = K(2.1), ThicknessM = 140e-9 }, new FilmLayer { Material = K(1.45, k), ThicknessM = 190e-9 },
            new FilmLayer { Material = K(2.1), ThicknessM = 95e-9 }, new FilmLayer { Material = K(1.45), ThicknessM = 60e-9 }
        };
        /// <summary>A long-pass edge: (0.5H L 0.5H)^8 quarter-wave design at 900 nm, reflecting below about 1000 nm and transmitting the 1030 nm band.</summary>
        private static JsonObject Edge() => O("kind", "quarterWave", "design", "(0.5H L 0.5H)^8", "designWavelengthM", 820e-9, "H", "hi", "L", "lo");
        private static JsonObject Mats() => O("hi", O("index", O("kind", "constant", "value", 2.1)), "lo", O("index", O("kind", "constant", "value", 1.45)), "glass", O("index", O("kind", "constant", "value", 1.5)));

        private static SystemDescription Sys1(JsonObject el, string topology = null)
        {
            var s = SystemDescription.FromJson(O("format", "ultrafast-system", "version", 2, "name", "splitter", "materials", Mats(), "elements", A(el)));
            if (topology != null) s.Topology = topology;
            return s;
        }
        private static RunSpec Run(double angleDeg = 30, double fwhm = 30e-15, int n = 4096, double window = 4e-12)
        {
            var p = Gauss(Lam, fwhm, 1e-9); p.Set("polarization", O("angleDeg", angleDeg));
            return Spec(p, O("grid", O("auto", false, "n", n, "windowS", window)));
        }
        private static BeamSplitterElement Element(JsonObject el) => (BeamSplitterElement)Compiler.Compile(Sys1(el), Run()).Elements[0].Active;
        private static double LossClosure(RunResult r) => Math.Abs(r.Input.TotalEnergyJ() - r.Output.TotalEnergyJ() - r.Records.Sum(x => x.LossJ.Values.Sum())) / r.Input.TotalEnergyJ();

        [Test(Category = "branches", Reference = "a lossless stack: |r|^2 + |t|^2 = 1 from both sides, t' = t and r' = -r* t / t* (Stokes relations; r', t' from the reversed stack lit from the substrate at the refracted angle), for x and y, 45 deg, planeOfIncidenceDeg 90 and 0, 0.8 to 1.25 of the carrier; and r, t on port a = ThinFilm.Evaluate of the stack (s along y: x is p)", Tolerance = "1e-12")]
        public void LosslessStack_UnitaryAndStokes()
        {
            foreach (var poi in new[] { 90.0, 0.0 })
            {
                var bs = Element(O("id", "bs", "type", "beamSplitter", "coating", Stack(), "substrate", "glass", "aoiDeg", 45.0, "planeOfIncidenceDeg", poi));
                for (double f = 0.8; f <= 1.25; f += 0.05)
                {
                    double w = f * W0;
                    var k = bs.Coefficients(w);
                    foreach (var (r, t, r2, t2, what) in new[] { (k.Rx, k.Tx, k.R2x, k.T2x, "x"), (k.Ry, k.Ty, k.R2y, k.T2y, "y") })
                    {
                        string where = what + ", poi " + poi + ", " + f.ToString("G3") + " omega_c";
                        Assert.Close(1, r.Magnitude * r.Magnitude + t.Magnitude * t.Magnitude, 0, 1e-12, where + ": |r|^2 + |t|^2");
                        Assert.Close(1, r2.Magnitude * r2.Magnitude + t2.Magnitude * t2.Magnitude, 0, 1e-12, where + ": |r'|^2 + |t'|^2");
                        Assert.Less((t2 - t).Magnitude, 1e-12, where + ": t' = t");
                        Assert.Less((r2 + Complex.Conjugate(r) * t / Complex.Conjugate(t)).Magnitude, 1e-12, where + ": r' = -r* t / t*");
                    }
                    var e = ThinFilm.Evaluate(w, Math.PI / 4, NAir(w), new Complex(1.5, 0), Layers());
                    var (pR, sR) = poi == 90 ? (k.Rx, k.Ry) : (k.Ry, k.Rx);
                    Assert.Less((pR - e.Rp).Magnitude + (sR - e.Rs).Magnitude, 1e-12, "r on port a is the transfer matrix's (p along " + (poi == 90 ? "x" : "y") + ")");
                    Assert.Greater((k.R2x + k.Rx).Magnitude, 1e-3, "an asymmetric stack: r' is not -r");
                }
            }
        }

        [Test(Category = "branches", Reference = "an absorbing stack (k 0.01 in its second layer): R + T + A = 1 with A the energy booked as \"coating\", Sequential (either continuing port) and Branched (both outputs delivered); A > 0 and A = 1 - |r|^2 - |t|^2 integrated over the spectrum", Tolerance = "1e-12 of the input energy")]
        public void AbsorbingStack_RPlusTPlusAIsOne()
        {
            foreach (var output in new[] { "c", "d" })
            {
                var r = Go(Sys1(O("id", "bs", "type", "beamSplitter", "coating", Stack(0.01), "substrate", "glass", "output", output)), Run());
                double ein = r.Input.TotalEnergyJ(), a = r.Records[0].LossJ["coating"];
                var bs = (BeamSplitterElement)r.Compiled.Elements[0].Active;
                double aSpec = 0, tot = 0; var om = r.Input.Grid.OmegaAbsolute;
                for (int i = 0; i < om.Length; i++)
                {
                    double ex = r.Input.Ax[i].Magnitude * r.Input.Ax[i].Magnitude, ey = r.Input.Ay[i].Magnitude * r.Input.Ay[i].Magnitude;
                    tot += ex + ey; if (ex + ey == 0) continue;
                    // the bins at omega <= 0 (FFT rounding noise) carry no wave: the stack is not defined there and the element passes nothing
                    if (om[i] <= 0) { aSpec += ex + ey; continue; }
                    var k = bs.Coefficients(om[i]);
                    aSpec += ex * (1 - k.Rx.Magnitude * k.Rx.Magnitude - k.Tx.Magnitude * k.Tx.Magnitude) + ey * (1 - k.Ry.Magnitude * k.Ry.Magnitude - k.Ty.Magnitude * k.Ty.Magnitude);
                }
                Console.WriteLine("    output " + output + ": absorbed " + (a / ein).ToString("G6") + " of the input");
                Assert.Greater(a / ein, 1e-3, "the stack absorbs");
                Assert.Close(aSpec / tot * ein, a, 1e-12, 0, "A = 1 - R - T over the spectrum");
                Assert.Close(0, LossClosure(r), 0, 1e-12, "R + T + A = 1 (Sequential, port " + output + ")");
            }
            var s = Sys1(O("id", "bs", "type", "beamSplitter", "coating", Stack(0.01), "substrate", "glass", "next", O("c", "end", "d", "virtual")), SystemGraph.Branched);
            var b = Go(s, Run());
            double outC = b.Output.TotalEnergyJ(), outD = b.At["bs#d"].TotalEnergyJ(), ab = b.Records.First(x => x.Id == "bs").LossJ["coating"];
            Assert.Close(b.Input.TotalEnergyJ(), outC + outD + ab, 1e-12, 0, "R + T + A = 1 (Branched)");
        }

        [Test(Category = "branches", Reference = "a dichroic with an edge stack, reflected port at 45 deg (p): output / input at every bin = r_p(omega) of ThinFilm.Evaluate; its group delay from the output field (central difference of arg over neighbouring bins) = the central difference of the transfer matrix's arg r at the same frequencies; the record's GDD = the second difference of arg r (h = 1e-5 omega)", Tolerance = "field 1e-12; group delay 1e-6; GDD 1e-6")]
        public void Dichroic_GroupDelay_IsTheTransferMatrix()
        {
            var r = Go(Sys1(O("id", "dc", "type", "dichroic", "coating", Edge(), "substrate", "glass", "output", "d")), Run(0, 60e-15, 8192, 16e-12));
            var om = r.Input.Grid.OmegaAbsolute; var layers = CoatingFactory.ExpandDesign("(0.5H L 0.5H)^8", new Dictionary<char, Material> { { 'H', K(2.1) }, { 'L', K(1.45) } }, 820e-9, "test");
            Complex Rp(double w) => ThinFilm.Evaluate(w, Math.PI / 4, NAir(w), new Complex(1.5, 0), layers).Rp;
            double pk = r.Input.Ax.Max(z => z.Magnitude);
            int ic = Array.IndexOf(r.Input.Ax.Select(z => z.Magnitude).ToArray(), pk);
            for (int i = 0; i < om.Length; i++)
            {
                if (r.Input.Ax[i].Magnitude < 1e-6 * pk) continue;
                Assert.Less((r.Output.Ax[i] / r.Input.Ax[i] - Rp(om[i])).Magnitude, 1e-12, "out / in = r_p at bin " + i);
            }
            double Gd(Func<int, Complex> f) => (f(ic + 1) / f(ic - 1)).Phase / (om[ic + 1] - om[ic - 1]);
            double gdField = Gd(i => r.Output.Ax[i] / r.Input.Ax[i]), gdTmm = Gd(i => Rp(om[i]));
            double wc = r.Input.Grid.FrameOmega, h = BeamSplitterElement.CoatingGddStep * wc;   // the reported carrier
            double gddTmm = ((Rp(wc + h) / Rp(wc)).Phase - (Rp(wc) / Rp(wc - h)).Phase) / (h * h);
            Console.WriteLine("    group delay " + (gdField * 1e15).ToString("G8") + " fs (transfer matrix " + (gdTmm * 1e15).ToString("G8") + " fs); GDD record " + (r.Records[0].Own.GddS2 * 1e30).ToString("G6") + " fs^2, TMM " + (gddTmm * 1e30).ToString("G6") + " fs^2; R(carrier) " + Rp(W0).Magnitude.ToString("G4"));
            Assert.Greater(Math.Abs(gdTmm), 1e-16, "the edge gives a group delay");
            Assert.Close(gdTmm, gdField, 1e-6, 0, "group delay");
            Assert.Close(gddTmm, r.Records[0].Own.GddS2, 1e-6, 0, "the reported GDD of the continuing port");
        }

        [Test(Category = "branches", Reference = "unitarity with r': a Mach-Zehnder of two lossless stack splitters (the second met on ports a and b) with unequal arms keeps the energy: output c + output d = input, nothing booked as absorbed. (An absorbing stack with coherent light on both inputs books its absorption per input beam, without the two beams' interference inside the coating: docs/design/limitations.md.)", Tolerance = "1e-12")]
        public void MachZehnder_OfStackSplitters_KeepsTheEnergy()
        {
            foreach (var k in new[] { 0.0 })
            {
                JsonObject Bs(string id, JsonObject next) => O("id", id, "type", "beamSplitter", "coating", Stack(k), "substrate", "glass", "next", next);
                var s = SystemDescription.FromJson(O("format", "ultrafast-system", "version", 2, "name", "mz", "materials", Mats(), "elements", A(
                    Bs("bs1", O("c", "arm", "d", "bs2:2")), O("id", "arm", "type", "delay", "delayS", 3e-15, "next", "bs2:1"), Bs("bs2", O("c", "end", "d", "virtual")))));
                s.Topology = SystemGraph.Branched;
                var r = Go(s, Run());
                double ein = r.Input.TotalEnergyJ(), eout = r.Output.TotalEnergyJ() + r.At["bs2#d"].TotalEnergyJ();
                double booked = r.Records.Where(x => x.Id.StartsWith("bs", StringComparison.Ordinal)).Sum(x => x.LossJ.TryGetValue("coating", out var v) ? v : 0);
                Console.WriteLine("    k " + k + ": out c " + (r.Output.TotalEnergyJ() / ein).ToString("G6") + ", d " + (r.At["bs2#d"].TotalEnergyJ() / ein).ToString("G6") + ", absorbed " + (booked / ein).ToString("G6"));
                Assert.Close(ein, eout + booked, 1e-12, 0, "energy: outputs + absorbed = input (k " + k + ")");
                if (k == 0) Assert.Close(0, booked, 0, 1e-12 * ein, "nothing absorbed in a lossless stack");
            }
        }

        [Test(Category = "branches", Reference = "the parametric splitters are unchanged: their fields are the input times sqrt(1 - R) or sqrt(R) (beamSplitter R 0.3; polarizingSplitter Tp 0.9, Rs 0.8; dichroic: the logistic edge, 10-90 % in ln 81 widths) with the same arithmetic as before the coating option, bit for bit", Tolerance = "exact (0)")]
        public void ParametricSplitters_AreUnchanged_BitForBit()
        {
            var run = Run();
            foreach (var (el, fx, fy) in new (JsonObject, Func<double, double>, Func<double, double>)[]
            {
                (O("id", "s", "type", "beamSplitter", "reflectivity", 0.3), _ => Math.Sqrt(1 - 0.3), _ => Math.Sqrt(1 - 0.3)),
                (O("id", "s", "type", "polarizingSplitter", "transmissionP", 0.9, "reflectivityS", 0.8), _ => Math.Sqrt(1 - (1 - 0.9)), _ => Math.Sqrt(1 - 0.8)),
                (O("id", "s", "type", "dichroic", "edgeWavelengthM", 1040e-9, "edgeWidthM", 20e-9), w => { double l = 2 * Math.PI * C / w, u = (l - 1040e-9) / (20e-9 / Math.Log(81)); return Math.Sqrt(1 - 1 / (1 + Math.Exp(-u))); }, null),
            })
            {
                var r = Go(Sys1(el), run);
                var om = r.Input.Grid.OmegaAbsolute;
                for (int i = 0; i < om.Length; i++)
                {
                    double ax = fx(om[i]), ay = (fy ?? fx)(om[i]);
                    Assert.True(r.Output.Ax[i] == r.Input.Ax[i] * new Complex(ax, 0) && r.Output.Ay[i] == r.Input.Ay[i] * new Complex(ay, 0), el.GetString("type", "") + ": bin " + i);
                }
                Assert.False(((BeamSplitterElement)r.Compiled.Elements[0].Active).IsComplex, "parametric");
            }
        }

        [Test(Category = "branches", Reference = "contract: a coating with a parametric ratio key (beamSplitter reflectivity, polarizingSplitter transmissionP, dichroic edgeWavelengthM, leakMirror transmission / gddFs2) is an error naming both; substrate or aoiDeg without a coating is an error; planeOfIncidenceDeg 45 with a coating is an error; a chirpedMirror coating with gddFs2 is an error naming both; a coating with \"nonlinear\" on a splitter is an error", Tolerance = "message text")]
        public void Conflicts_AreErrors_NamingBothKeys()
        {
            string Msg(JsonObject el) { try { Compiler.Compile(Sys1(el), Run()); return null; } catch (Exception ex) { return ex.Message; } }
            foreach (var (type, key, v) in new (string, string, double)[] { ("beamSplitter", "reflectivity", 0.5), ("polarizingSplitter", "transmissionP", 0.9), ("dichroic", "edgeWavelengthM", 1e-6), ("leakMirror", "transmission", 0.01), ("leakMirror", "gddFs2", -50.0) })
            {
                var m = Msg(O("id", "s", "type", type, "coating", Stack(), key, v));
                Assert.True(m != null && m.Contains("\"coating\"") && m.Contains("\"" + key + "\"") && m.Contains("give one"), type + " + " + key + ": " + m);
            }
            var m2 = Msg(O("id", "s", "type", "beamSplitter", "aoiDeg", 45.0));
            Assert.True(m2 != null && m2.Contains("\"aoiDeg\"") && m2.Contains("needs \"coating\""), "aoiDeg without a coating: " + m2);
            var m3 = Msg(O("id", "s", "type", "beamSplitter", "coating", Stack(), "planeOfIncidenceDeg", 45.0));
            Assert.True(m3 != null && m3.Contains("planeOfIncidenceDeg") && m3.Contains("rotator"), "planeOfIncidence 45: " + m3);
            var m4 = Msg(O("id", "cm", "type", "chirpedMirror", "coating", Stack(), "gddFs2", -100.0));
            Assert.True(m4 != null && m4.Contains("\"coating\"") && m4.Contains("\"gddFs2\""), "chirped mirror: " + m4);
            var nl = Stack(); nl.Set("nonlinear", O("n2M2PerW", 1e-19, "areaM2", 1e-8));
            var m5 = Msg(O("id", "s", "type", "beamSplitter", "coating", nl));
            Assert.True(m5 != null && m5.Contains("nonlinear"), "nonlinear on a splitter: " + m5);
        }

        [Test(Category = "branches", Reference = "a chirped mirror with a coating, 3 bounces at 10 deg (s along y): output / input = r(omega)^3 of the transfer matrix up to the frame (a constant phase and a delay): |out / in| = |r|^3 and the phase residual after removing a line in omega; the reflection loss is booked as \"coating\" and the budget closes; and a leakMirror with a coating continues on its reflected port (out) with r and leaks t", Tolerance = "1e-12 (magnitude), 1e-9 rad (phase), budget 1e-12")]
        public void ChirpedMirrorAndLeakMirror_WithACoating_AreTheStack()
        {
            var r = Go(Sys1(O("id", "cm", "type", "chirpedMirror", "coating", Stack(), "substrate", "glass", "aoiDeg", 10.0, "bounces", 3)), Run(90));
            var om = r.Input.Grid.OmegaAbsolute; double pk = r.Input.Ay.Max(z => z.Magnitude);
            var idx = Enumerable.Range(0, om.Length).Where(i => r.Input.Ay[i].Magnitude > 1e-3 * pk).ToArray();
            var ph = new double[idx.Length];
            for (int j = 0; j < idx.Length; j++)
            {
                int i = idx[j];
                var rs = ThinFilm.Evaluate(om[i], 10 * Math.PI / 180, NAir(om[i]), new Complex(1.5, 0), Layers()).Rs; var r3 = rs * rs * rs;
                var ratio = r.Output.Ay[i] / r.Input.Ay[i];
                Assert.Close(r3.Magnitude, ratio.Magnitude, 1e-12, 0, "|r|^3 at bin " + i);
                ph[j] = (ratio / r3).Phase;
                if (j > 0) { while (ph[j] - ph[j - 1] > Math.PI) ph[j] -= 2 * Math.PI; while (ph[j] - ph[j - 1] < -Math.PI) ph[j] += 2 * Math.PI; }
            }
            double mx = idx.Average(i => om[i]), my = ph.Average(), sxy = 0, sxx = 0;
            for (int j = 0; j < idx.Length; j++) { sxy += (om[idx[j]] - mx) * (ph[j] - my); sxx += (om[idx[j]] - mx) * (om[idx[j]] - mx); }
            double worst = 0;
            for (int j = 0; j < idx.Length; j++) worst = Math.Max(worst, Math.Abs(ph[j] - (my + sxy / sxx * (om[idx[j]] - mx))));
            Assert.Less(worst, 1e-9, "phase = arg r^3 up to a constant and a delay");
            Assert.True(r.Records[0].LossJ.ContainsKey("coating"), "reflection loss booked as coating");
            Assert.Close(0, LossClosure(r), 0, 1e-12, "budget closes");
            // leakMirror: out is the reflection (r), the leak the transmission (t)
            var lm = Element(O("id", "lm", "type", "leakMirror", "coating", Stack(), "substrate", "glass", "aoiDeg", 0.0));
            var e0 = ThinFilm.Evaluate(W0, 0, NAir(W0), new Complex(1.5, 0), Layers());
            Assert.Less((lm.Coefficient("in", "out", W0, W0).X - e0.Rp).Magnitude, 1e-12, "leakMirror in -> out = r");
            Assert.Less((lm.Coefficient("in", "leak", W0, W0).X - e0.Tp).Magnitude, 1e-12, "leakMirror in -> leak = t");
            Assert.Equal("out", lm.ContinuingPort, "the reflected port continues");
        }

        [Test(Category = "branches", Reference = "contract: there is no light at omega <= 0, so a coating splitter's coefficients are zero there (not NaN), from both ports, also when asked directly", Tolerance = "exact")]
        public void Coefficients_AtNonPositiveFrequency_AreZero()
        {
            var bs = Element(O("id", "bs", "type", "beamSplitter", "coating", Stack(), "substrate", "glass", "aoiDeg", 45.0));
            foreach (var w in new[] { 0.0, -W0, double.NaN })
            {
                var k = bs.Coefficients(w);
                foreach (var z in new[] { k.Rx, k.Ry, k.Tx, k.Ty, k.R2x, k.R2y, k.T2x, k.T2y }) Assert.Equal(Complex.Zero, z, "omega = " + w);
                Assert.True(k.FromSubstrateError == null, "no error text at omega = " + w);
            }
        }

        // ------------------------------------------------------------------------------------------ follow-ups of the physics review

        [Test(Category = "branches", Reference = "contract: a stack splitter whose medium (n 1.5) is denser than its substrate (Air) at aoiDeg 45: n_medium sin(aoi) = 1.06 >= n_substrate, so light from the substrate has no propagating angle (total internal reflection). Port a works (a note; |r|^2 = 1 for the lossless stack); light on the substrate side (side 2) is an error naming the element, the medium, the substrate, aoiDeg and the fix (aoiDeg below asin(n_s / n_medium) = 41.8 deg)", Tolerance = "message text; |r|^2 1e-12")]
        public void SubstrateSide_BeyondTheCriticalAngle_IsAnErrorNamingTheFix()
        {
            JsonObject Bs(int side) => O("id", "bs", "type", "beamSplitter", "coating", Stack(), "medium", "glass", "substrate", "Air", "aoiDeg", 45.0, "side", side, "output", "d");
            var ok = Go(Sys1(Bs(1)), Run());
            Assert.True(ok.Records[0].Notes.Any(n => n.Contains("total internal reflection")), "a note on port a: " + string.Join(" | ", ok.Records[0].Notes));
            Assert.Close(ok.Input.TotalEnergyJ(), ok.Output.TotalEnergyJ(), 1e-12, 0, "port a: the lossless stack reflects totally");
            string msg = null;
            try { Go(Sys1(Bs(2)), Run()); } catch (Exception ex) { msg = ex.Message; }
            Assert.True(msg != null, "light from the substrate beyond the critical angle must be an error");
            double crit = Math.Asin(NAir(W0).Real / 1.5) * 180 / Math.PI;
            Console.WriteLine("    " + msg);
            Assert.True(msg.Contains("element 'bs'") && msg.Contains("(glass, n = 1.5)") && msg.Contains("(Air,") && msg.Contains("aoiDeg = 45") && msg.Contains("total internal reflection")
                && msg.Contains("below " + crit.ToString("G4", System.Globalization.CultureInfo.InvariantCulture) + " deg"), "what, where and the fix: " + msg);
        }

        [Test(Category = "branches", Reference = "the Stokes relations r' = -r* t / t*, t' = t hold for a lossless coating only (Born & Wolf, sec. 1.6): an \"ar\" coating (not a stack) with R 0.3, T 0.6 (R + T = 0.9) lit from the substrate side warns once, with the defect 1 - R - T = 0.1 and the fix; the same coating lit on port a, and R 0.3, T 0.7 lit from the substrate, do not warn", Tolerance = "defect 1e-3 (G3 in the message)")]
        public void NonStackCoating_WithLoss_LitFromTheSubstrate_WarnsThatStokesIsApproximate()
        {
            JsonObject Bs(double t, int side) => O("id", "bs", "type", "beamSplitter", "coating", O("kind", "ar", "R", 0.3, "T", t), "substrate", "glass", "side", side);
            bool Warned(RunResult r) => r.Warnings.Any(w => w.Contains("Stokes relations") && w.Contains("lossless"));
            var lossySub = Go(Sys1(Bs(0.6, 2)), Run());
            var w0 = lossySub.Warnings.FirstOrDefault(w => w.Contains("Stokes relations"));
            Console.WriteLine("    " + w0);
            Assert.True(w0 != null && w0.Contains("Element 'bs'") && w0.Contains("1 - 0.1 at") && w0.Contains("as a stack"), "what, where, size and fix: " + string.Join(" | ", lossySub.Warnings));
            Assert.Equal(1, lossySub.Warnings.Count(w => w.Contains("Stokes relations")), "warned once");
            Assert.False(Warned(Go(Sys1(Bs(0.6, 1)), Run())), "port a uses r and t directly: no warning");
            Assert.False(Warned(Go(Sys1(Bs(0.7, 2)), Run())), "a lossless coating: no warning");
        }

        [Test(Category = "branches", Reference = "symmetry: at normal incidence s and p are the same wave, so a stack splitter has r_x = r_y, t_x = t_y, r'_x = r'_y, t'_x = t'_y (both planeOfIncidenceDeg), 0.8 to 1.25 of the carrier; and r = the Airy reflection of the first layer alone where the stack is one layer", Tolerance = "1e-14")]
        public void NormalIncidence_XAndYAreEqual()
        {
            foreach (var poi in new[] { 90.0, 0.0 })
            {
                var bs = Element(O("id", "bs", "type", "beamSplitter", "coating", Stack(0.01), "substrate", "glass", "aoiDeg", 0.0, "planeOfIncidenceDeg", poi));
                for (double f = 0.8; f <= 1.25; f += 0.05)
                {
                    var k = bs.Coefficients(f * W0);
                    string where = "poi " + poi + ", " + f.ToString("G3") + " omega_c";
                    Assert.Less((k.Rx - k.Ry).Magnitude, 1e-14, where + ": r_x = r_y");
                    Assert.Less((k.Tx - k.Ty).Magnitude, 1e-14, where + ": t_x = t_y");
                    Assert.Less((k.R2x - k.R2y).Magnitude, 1e-14, where + ": r'_x = r'_y");
                    Assert.Less((k.T2x - k.T2y).Magnitude, 1e-14, where + ": t'_x = t'_y");
                    Assert.Greater(k.Rx.Magnitude, 1e-3, where + ": the stack reflects");
                }
            }
        }

        /// <summary>The group delay d arg r / d omega of one layer (n1, d) between n0 and ns at normal incidence, in closed form (exp(-i omega t), forward
        /// exp(+i k z)): r = (r01 + r12 u) / (1 + r01 r12 u), u = exp(2 i delta), delta = omega n1 d / c, r_ab = (n_a - n_b) / (n_a + n_b); so
        /// d arg r / d omega = 2 tau1 [Re(r12 u / (r01 + r12 u)) - Re(r01 r12 u / (1 + r01 r12 u))], tau1 = n1 d / c (constant indices).</summary>
        private static double SingleLayerGroupDelay(double w, double n0, double n1, double d, double ns)
        {
            double r01 = (n0 - n1) / (n0 + n1), r12 = (n1 - ns) / (n1 + ns), tau1 = n1 * d / C;
            var u = Complex.FromPolarCoordinates(1, 2 * w * tau1);
            return 2 * tau1 * ((r12 * u / (r01 + r12 * u)).Real - (r01 * r12 * u / (1 + r01 * r12 * u)).Real);
        }

        [Test(Category = "branches", Reference = "the absolute sign of the group delay (E = Re{A exp(-i omega0 t)}: a delay tau multiplies the spectrum by exp(+i omega tau), so a positive d arg r / d omega puts the pulse later; docs/concepts.md): a single layer (n 2.1, 21 quarter waves at 1030 nm) on glass (n 1.5) as a beamSplitter at normal incidence, reflected port: the output's temporal centroid minus the input's = the closed-form group delay of the layer (SingleLayerGroupDelay) averaged over the reflected spectrum |r A|^2; at the carrier the closed form is positive here, and the pulse leaves later. And a one-layer quarter wave: the closed form at the carrier against the transfer matrix (central difference)", Tolerance = "centroid 1e-6 of the delay; closed form vs transfer matrix 1e-7")]
        public void GroupDelaySign_OfASingleLayer_IsTheClosedForm_AndDelaysThePulse()
        {
            double d = 21 * Lam / (4 * 2.1);
            var el = O("id", "bs", "type", "beamSplitter", "coating", O("kind", "stack", "layers", A(O("n", 2.1, "thicknessM", d))), "substrate", "glass", "aoiDeg", 0.0, "output", "d");
            var r = Go(Sys1(el), Run(0, 600e-15, 8192, 40e-12));
            var t = r.Input.Grid.Time;
            double Centroid(PulseField p) => PulseMetrics.Moments(t, PulseMetrics.TemporalPower(p)).Mean;
            double shift = Centroid(r.Output) - Centroid(r.Input);
            var om = r.Input.Grid.OmegaAbsolute; double num = 0, den = 0;
            var bs = (BeamSplitterElement)r.Compiled.Elements[0].Active;
            for (int i = 0; i < om.Length; i++)
            {
                double pw = r.Input.Ax[i].Magnitude * r.Input.Ax[i].Magnitude;
                if (pw == 0) continue;
                double rr = bs.Coefficients(om[i]).Rx.Magnitude; rr *= rr;
                num += pw * rr * SingleLayerGroupDelay(om[i], NAir(om[i]).Real, 2.1, d, 1.5); den += pw * rr;
            }
            double gdC = SingleLayerGroupDelay(W0, NAir(W0).Real, 2.1, d, 1.5);
            Console.WriteLine("    group delay at the carrier " + (gdC * 1e15).ToString("G6") + " fs; spectral mean " + (num / den * 1e15).ToString("G8") + " fs; centroid shift " + (shift * 1e15).ToString("G8") + " fs");
            Assert.Greater(gdC, 1e-15, "the test layer has a positive group delay at the carrier");
            Assert.Close(num / den, shift, 1e-6, 0, "the reflected pulse moves by the closed-form group delay (later for a positive d arg r / d omega)");
            // the closed form against the transfer matrix for a single quarter-wave layer (and the 21-quarter-wave layer)
            foreach (var dd in new[] { Lam / (4 * 2.1), d })
            {
                var layers = new List<FilmLayer> { new FilmLayer { Material = K(2.1), ThicknessM = dd } };
                double h = 1e-6 * W0;
                double tmm = (ThinFilm.Evaluate(W0 + h, 0, new Complex(NAir(W0 + h).Real, 0), new Complex(1.5, 0), layers).Rs / ThinFilm.Evaluate(W0 - h, 0, new Complex(NAir(W0 - h).Real, 0), new Complex(1.5, 0), layers).Rs).Phase / (2 * h);
                Assert.Close(SingleLayerGroupDelay(W0, NAir(W0).Real, 2.1, dd, 1.5), tmm, 1e-6, 1e-22, "closed form = transfer matrix, d = " + (dd * 1e9).ToString("G5") + " nm");
            }
        }

        /// <summary>A stack with a feature far narrower than 1e-3 of the carrier frequency: a 300 um layer (n 1.45) between two quarter-wave layers (n 2.1):
        /// its fringes are 2.2e12 rad/s apart, 1.2e-3 of omega_c.</summary>
        private static JsonObject Etalon() => O("kind", "stack", "designWavelengthM", Lam, "layers", A(O("n", 2.1, "qwot", 1.0), O("n", 1.45, "thicknessM", 300e-6), O("n", 2.1, "qwot", 1.0)));
        private static List<FilmLayer> EtalonLayers() => new List<FilmLayer> { new FilmLayer { Material = K(2.1), ThicknessM = Lam / (4 * 2.1) }, new FilmLayer { Material = K(1.45), ThicknessM = 300e-6 }, new FilmLayer { Material = K(2.1), ThicknessM = Lam / (4 * 2.1) } };
        /// <summary>The GDD of f at w by a central second difference of arg f with step h.</summary>
        private static double Gdd(Func<double, Complex> f, double w, double h) => ((f(w + h) / f(w)).Phase - (f(w) / f(w - h)).Phase) / (h * h);

        [Test(Category = "branches", Reference = "a stack feature narrower than the old 1e-3 omega step (a 300 um layer between quarter-wave layers: fringes 1.2e-3 omega_c apart): the reported GDD of a splitter's reflected port (PortDispersion) and of a chirped mirror's two bounces (BounceCoating) = the GDD of the transfer matrix's r (r^2) by a second difference with step 1e-7 omega (converged: the 2e-7 step agrees to 1e-4), both at the reported carrier (FrameOmega); the old step 1e-3 omega is off by more than 50 %", Tolerance = "3e-4 (the 1e-6 step's truncation error, about (h / fringe period)^2, is 1e-4 for this feature)")]
        public void NarrowStackFeature_GddIsResolved()
        {
            var run = Run(0, 600e-15, 8192, 40e-12);
            var bsRun = Go(Sys1(O("id", "bs", "type", "beamSplitter", "coating", Etalon(), "substrate", "glass", "aoiDeg", 0.0, "output", "d")), run);
            double wc = bsRun.Input.Grid.FrameOmega;   // the reported carrier
            Complex R(double w) => ThinFilm.Evaluate(w, 0, NAir(w), new Complex(1.5, 0), EtalonLayers()).Rp;
            double fine = Gdd(R, wc, 1e-7 * wc), fine2 = Gdd(R, wc, 2e-7 * wc), coarse = Gdd(R, wc, 1e-3 * wc);
            Console.WriteLine("    splitter: GDD record " + (bsRun.Records[0].Own.GddS2 * 1e30).ToString("G6") + " fs^2, reference " + (fine * 1e30).ToString("G6") + " fs^2 (2e-7 step " + (fine2 * 1e30).ToString("G6") + ", old 1e-3 step " + (coarse * 1e30).ToString("G6") + ")");
            Assert.Close(fine, fine2, 1e-4, 0, "the reference has converged");
            Assert.Greater(Math.Abs(coarse / fine - 1), 0.5, "the old step cannot resolve the feature (the test can tell)");
            Assert.Close(fine, bsRun.Records[0].Own.GddS2, 3e-4, 0, "splitter: reported GDD of the reflected port");
            var cm = Go(Sys1(O("id", "cm", "type", "chirpedMirror", "coating", Etalon(), "substrate", "glass", "aoiDeg", 0.0, "bounces", 2)), run);
            double wf = cm.Input.Grid.FrameOmega;
            Complex R2(double w) { var z = ThinFilm.Evaluate(w, 0, NAir(w), new Complex(1.5, 0), EtalonLayers()).Rs; return z * z; }
            double ref2 = Gdd(R2, wf, 1e-7 * wf);
            Console.WriteLine("    chirped mirror (2 bounces): GDD record " + (cm.Records[0].Own.GddS2 * 1e30).ToString("G6") + " fs^2, reference " + (ref2 * 1e30).ToString("G6") + " fs^2");
            Assert.Close(ref2, cm.Records[0].Own.GddS2, 3e-4, 0, "chirped mirror: reported GDD of r^2");
        }
    }
}
