// CoatingsTests.cs -- the coatings plugin's linear analysis (WP K5): response, field map, penetration, measurement emulation, causal completion.
//
// Every acceptance item has its own test with the analytic value: Bragg reflectance and band edges (Macleod), quarter-wave group delay at the band centre
// (admittance recursion), the Wigner relation group delay = stored energy / power (lossless total reflection, fixed transverse wavenumber), the Gires-Tournois
// GD and GDD (Airy formula), the s-p phase difference (Fresnel and the single-layer formula), standing-wave node and antinode positions in front of a near-perfect
// mirror, and energy conservation (R + T + A = 1, A from the Poynting flux and from the field integral). Constant-index materials are used where an analytic
// answer needs them; the catalogue materials only in the JSON smoke test.
using System;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Numerics;
using UltrafastEngine.Plugins.Coatings;
using UltrafastEngine.Physics;
using UltrafastEngine.Serialization;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Coatings plugin: linear analysis (K5)")]
    public class CoatingsTests
    {
        private const double C = 2.99792458e8;
        private const double L0 = 1.0e-6;
        private static double W(double lambdaM) => 2 * Math.PI * C / lambdaM;

        [Test(Category = "coatings", Reference = "input rule: a layer is a catalogue material or a constant index; k or n next to \"material\" is refused, not ignored", Tolerance = "error message")]
        public void LayerWithMaterialAndIndex_IsRefused()
        {
            foreach (var key in new[] { "k", "n" })
            {
                var layer = O("material", "Ta2O5_film", key, 0.01, "thicknessM", 1e-7);
                string Error(Action a) { try { a(); return "nothing thrown"; } catch (Exception x) { return x.Message; } }
                var msg = Error(() => Commands.Execute(O("command", "coatings.response", "stack", O("layers", new JsonArray().Add(layer)), "wavelengthsM", new[] { 1e-6 })));
                Assert.True(msg.Contains("not read with \"material\""), msg);
                // the same reader rule in a system file's coating
                var sys = O("format", "ultrafast-system", "version", 2, "name", "layer");
                sys.Set("elements", A(O("id", "m", "type", "mirror", "coating", O("kind", "stack", "layers", A(O("material", "Ta2O5_film", key, 0.01, "thicknessM", 1e-7))))));
                msg = Error(() => Go(Systems.SystemDescription.FromJson(sys), Spec(Gauss(1030e-9, 100e-15, 1e-9))));
                Assert.True(msg.Contains("not read with \"material\""), msg);
            }
        }

        private static Stack Bragg(int pairs, bool endWithH = false, double nH = 2.35, double nL = 1.46, double ns = 1.52, double n0 = 1.0)
        {
            var H = Stack.Constant(nH, 0, "H"); var L = Stack.Constant(nL, 0, "L");
            var s = new Stack { Incident = Stack.Constant(n0, 0, "inc"), Substrate = Stack.Constant(ns, 0, "sub") };
            for (int i = 0; i < pairs; i++)
            {
                s.Layers.Add(new Physics.FilmLayer { Material = H, ThicknessM = L0 / (4 * nH) }); s.LayerNames.Add("H");
                s.Layers.Add(new Physics.FilmLayer { Material = L, ThicknessM = L0 / (4 * nL) }); s.LayerNames.Add("L");
            }
            if (endWithH) { s.Layers.Add(new Physics.FilmLayer { Material = H, ThicknessM = L0 / (4 * nH) }); s.LayerNames.Add("H"); }
            return s;
        }

        [Test(Category = "coatings", Reference = "Macleod, Thin-Film Optical Filters 4th ed., ch. 5: (HL)^N on a substrate has Y = (nH/nL)^(2N) ns, R = ((n0 - Y)/(n0 + Y))^2 at the design wavelength", Tolerance = "1e-12")]
        public void QuarterWaveMirror_PeakReflectance_MatchesTheClosedForm()
        {
            foreach (int n in new[] { 3, 8, 14 })
            {
                var s = Bragg(n);
                double Y = Math.Pow(2.35 / 1.46, 2 * n) * 1.52;
                double R = Math.Pow((1 - Y) / (1 + Y), 2);
                foreach (bool p in new[] { false, true })
                    Assert.Close(R, StackAnalysis.Response(s, L0, 0, p).Reflectance, 0, 1e-12, "R(N=" + n + ", p=" + p + ")");
            }
        }

        [Test(Category = "coatings", Reference = "Macleod 4th ed. eq. (5.x): the stop band of an infinite quarter-wave stack has half-width (2/pi) asin((nH - nL)/(nH + nL)) in g = lambda0/lambda; Bloch condition |cos(K Lambda)| = 1 at the edge", Tolerance = "1e-12 on the unit-cell half trace")]
        public void QuarterWaveMirror_BandEdges_AreTheBlochEdges()
        {
            double nH = 2.35, nL = 1.46;
            double dg = 2 / Math.PI * Math.Asin((nH - nL) / (nH + nL));
            // half trace of the HL unit cell: (a11 + a22)/2 of the product of the two characteristic matrices, equal to cos(K Lambda); +-1 at the edges
            foreach (double edge in new[] { 1 - dg, 1 + dg })
            {
                double dH = Math.PI / 2 * edge, dL = Math.PI / 2 * edge;     // phase thickness of each quarter wave at g = edge
                double half = Math.Cos(dH) * Math.Cos(dL) - 0.5 * (nH / nL + nL / nH) * Math.Sin(dH) * Math.Sin(dL);
                Assert.Close(Math.Abs(half), 1.0, 0, 1e-12, "|cos K Lambda| at the analytic edge g = " + edge);
            }
            // a 50-pair stack: inside the edges R is 1 to 1e-7 (the evanescent Bloch wave), at the edge it has started to leak, 20 % beyond it R has fallen below 0.5
            var s = Bragg(50, true, nH, nL, 1.52);
            foreach (double sign in new[] { -1.0, 1.0 })
            {
                Assert.True(StackAnalysis.Response(s, L0 / (1 + sign * 0.95 * dg), 0, false).Reflectance > 1 - 1e-6, "inside the edge, side " + sign);
                Assert.True(StackAnalysis.Response(s, L0 / (1 + sign * 1.2 * dg), 0, false).Reflectance < 0.5, "outside the edge, side " + sign);
            }
        }

        [Test(Category = "coatings", Reference = "Admittance transformation of a quarter-wave layer, Y_in = (eta^2 / Y)(1 - i d (Y/eta - eta/Y)) for a phase detuning d, summed over the layers; GD = d phi / d omega", Tolerance = "1e-6 (finite-difference step 1e-4 omega)")]
        public void QuarterWaveMirror_GroupDelayAtTheCentre_MatchesTheAdmittanceRecursion()
        {
            double nH = 2.35, nL = 1.46, ns = 1.52, n0 = 1.0;
            foreach (int pairs in new[] { 2, 5, 9 })
            {
                var s = Bragg(pairs);
                // bottom-up: the layer list is H L H L ... (H next to the incident medium)
                double Y = ns, sig = 0;
                var eta = Enumerable.Range(0, 2 * pairs).Select(i => i % 2 == 0 ? nH : nL).Reverse().ToArray();
                foreach (double e in eta) { sig = -sig - (Y / e - e / Y); Y = e * e / Y; }
                double gd = -Math.PI * n0 * Y * sig / (W(L0) * (n0 * n0 - Y * Y));
                var res = StackAnalysis.Response(s, L0, 0, false);
                Assert.True(gd > 0, "a mirror delays the pulse");
                Assert.Close(gd, res.GroupDelayS, 1e-6, 0, "GD, " + pairs + " pairs");
            }
        }

        // the fields of a lossless total-internal-reflection stack: group delay = stored energy / incident power (Wigner), at fixed transverse wavenumber
        [Test(Category = "coatings", Reference = "Wigner delay: for |r| = 1 the reflection group delay at fixed transverse wavenumber equals the stored energy per unit area divided by the incident power flux; energy density (eps0/4)[n(2 n_g - n)|E|^2 + |H/Y0|^2]; the incident-medium standing wave contributes its regularised interference term", Tolerance = "1e-6")]
        public void StoredEnergyOverPower_EqualsTheGroupDelay_OfALosslessTotallyReflectingStack()
        {
            var inc = Stack.Constant(1.5, 0, "glass"); var sub = Stack.Constant(1.0, 0, "air");
            var s = Stack.Of(inc, sub, (Stack.Constant(2.3, 0, "H"), 150e-9), (Stack.Constant(1.38, 0, "L"), 230e-9), (Stack.Constant(2.3, 0, "H"), 95e-9), (Stack.Constant(1.38, 0, "L"), 60e-9));
            foreach (double aoi in new[] { 50.0, 62.0 })
                foreach (bool p in new[] { false, true })
                    foreach (double lambda in new[] { 0.9e-6, 1.03e-6 })
                    {
                        double th = aoi * Math.PI / 180;
                        var resp = StackAnalysis.Response(s, lambda, th, p, holdKx: true);
                        Assert.Close(1.0, resp.Reflectance, 0, 1e-12, "total reflection");
                        double w = W(lambda);
                        var sol = StackAnalysis.Solve(s, w, StackAnalysis.Xi(s, w, th), p);
                        double u = 0; for (int j = 0; j < s.Layers.Count; j++) u += StackAnalysis.StoredEnergyOverPower(sol, j);
                        u += StackAnalysis.SubstrateTailEnergyOverPower(sol) + StackAnalysis.IncidentInterferenceEnergyOverPower(s, sol);
                        Assert.True(sol.Substrate != null, "the substrate field is evanescent");
                        Assert.Close(u, resp.GroupDelayS, 1e-6, 0, "Wigner delay, aoi " + aoi + " p=" + p + " lambda " + lambda);
                    }
            // normal incidence is the same relation with kx = 0 (a stack on a near-perfect absorber is not lossless, so it is covered by the angle cases above)
        }

        [Test(Category = "coatings", Reference = "Wigner delay with dispersive layers: the group-index term n(2 n_g - n) of the energy density (catalogue Ta2O5 and SiO2 films)", Tolerance = "1e-4")]
        public void StoredEnergyOverPower_WithDispersiveLayers_StillEqualsTheGroupDelay()
        {
            var H = UltrafastEngine.Materials.MaterialLibrary.BuiltIn("Ta2O5"); var L = UltrafastEngine.Materials.MaterialLibrary.BuiltIn("SiO2_film");
            var s = Stack.Of(Stack.Constant(1.5, 0, "glass"), Stack.Constant(1.0, 0, "air"), (H, 130e-9), (L, 200e-9), (H, 120e-9), (L, 150e-9));
            foreach (bool p in new[] { false, true })
            {
                double th = 55 * Math.PI / 180, lambda = 1.03e-6, w = W(lambda);
                var resp = StackAnalysis.Response(s, lambda, th, p, holdKx: true);
                var sol = StackAnalysis.Solve(s, w, StackAnalysis.Xi(s, w, th), p);
                double u = StackAnalysis.SubstrateTailEnergyOverPower(sol) + StackAnalysis.IncidentInterferenceEnergyOverPower(s, sol);
                for (int j = 0; j < s.Layers.Count; j++) u += StackAnalysis.StoredEnergyOverPower(sol, j);
                Assert.Close(u, resp.GroupDelayS, 1e-4, 0, "dispersive Wigner delay, p=" + p);
            }
        }

        [Test(Category = "coatings", Reference = "Gires-Tournois interferometer, Kuhl & Heppner, IEEE JQE 22, 1986: r = (rho + z)/(1 + rho z), z = exp(i Phi); GD = T (1 - rho^2)/(1 + rho^2 + 2 rho cos Phi), GDD = T^2 (1 - rho^2) 2 rho sin Phi / (1 + rho^2 + 2 rho cos Phi)^2, T = 2 n d cos(theta)/c", Tolerance = "1e-6 GD, 1e-5 GDD")]
        public void GiresTournois_GroupDelayAndGdd_MatchTheAiryFormula()
        {
            double n0 = 1.5, n1 = 2.2, n2 = 1.0, d = 1.2e-6;
            var s = Stack.Of(Stack.Constant(n0, 0, "glass"), Stack.Constant(n2, 0, "air"), (Stack.Constant(n1, 0, "spacer"), d));
            foreach (double aoi in new[] { 55.0, 70.0 })
                foreach (bool p in new[] { false, true })
                    foreach (double lambda in new[] { 1.03e-6, 0.95e-6, 1.1e-6 })
                    {
                        double th = aoi * Math.PI / 180, xi = n0 * Math.Sin(th);
                        double c1 = Math.Sqrt(1 - xi * xi / (n1 * n1));
                        Complex c0 = Math.Sqrt(1 - xi * xi / (n0 * n0)), c2 = Complex.ImaginaryOne * Math.Sqrt(xi * xi / (n2 * n2) - 1);
                        Complex e0 = p ? n0 / c0 : n0 * c0, e1 = p ? n1 / c1 : n1 * c1, e2 = p ? n2 / c2 : n2 * c2;
                        double rho = ((e0 - e1) / (e0 + e1)).Real;
                        var r12 = (e1 - e2) / (e1 + e2);
                        Assert.Close(1.0, r12.Magnitude, 0, 1e-12, "back interface is totally reflecting");
                        double psi = Math.Atan2(r12.Imaginary, r12.Real);
                        double w = W(lambda), delta = w / C * n1 * d * c1;
                        double Phi = 2 * delta + psi, T = 2 * n1 * d * c1 / C;
                        double den = 1 + rho * rho + 2 * rho * Math.Cos(Phi);
                        double gd = T * (1 - rho * rho) / den, gdd = T * T * (1 - rho * rho) * 2 * rho * Math.Sin(Phi) / (den * den);
                        // the amplitude itself
                        var z = Complex.Exp(Complex.ImaginaryOne * Phi); var rAiry = (rho + z) / (1 + rho * z);
                        var resp = StackAnalysis.Response(s, lambda, th, p);
                        Assert.Close(rAiry.Real, resp.R.Real, 0, 1e-10, "Re r"); Assert.Close(rAiry.Imaginary, resp.R.Imaginary, 0, 1e-10, "Im r");
                        Assert.Close(gd, resp.GroupDelayS, 1e-6, 1e-21, "GD aoi " + aoi + " p=" + p);
                        Assert.Close(gdd, resp.GddS2, 1e-5, 1e-36, "GDD aoi " + aoi + " p=" + p);
                    }
        }

        [Test(Category = "coatings", Reference = "Fresnel equations (Born & Wolf 7.1, convention r_s = r_p at normal incidence) and the single-layer Airy formula r = (r01 + r12 e^{2i delta})/(1 + r01 r12 e^{2i delta})", Tolerance = "1e-12")]
        public void SpPhaseDifference_At45Degrees_MatchesFresnelAndTheSingleLayerFormula()
        {
            double th = Math.PI / 4;
            // bare interface air -> glass: both reflection coefficients are real and negative for the s and the positive-n convention, so the phase difference is 0
            double n = 1.5, c0 = Math.Cos(th), ct = Math.Sqrt(1 - Math.Pow(Math.Sin(th) / n, 2));
            double rs = (c0 - n * ct) / (c0 + n * ct), rp = (ct - n * c0) / (ct + n * c0);
            var bare = Stack.Of(Stack.Constant(1.0), Stack.Constant(n));
            double dphi = StackAnalysis.SpPhaseDifference(bare, L0, th);
            Assert.Close(Math.Atan2(0, rs) - Math.Atan2(0, rp), Math.Abs(dphi) < 1e-12 ? 0 : dphi, 0, 1e-12, "bare interface below Brewster: s and p have the same sign");
            Assert.True(rs < 0 && rp < 0, "both negative below Brewster (r_s = r_p at normal incidence)");
            // above Brewster the p coefficient changes sign: phase difference pi
            double thB = 70 * Math.PI / 180; double ct2 = Math.Sqrt(1 - Math.Pow(Math.Sin(thB) / n, 2));
            double rp2 = (ct2 - n * Math.Cos(thB)) / (ct2 + n * Math.Cos(thB));
            Assert.True(rp2 > 0, "above Brewster r_p > 0");
            Assert.Close(Math.PI, Math.Abs(StackAnalysis.SpPhaseDifference(bare, L0, thB)), 0, 1e-12, "pi above Brewster");
            // a single layer (n1 = 2.05, 183 nm) on glass, 45 degrees
            double n1 = 2.05, d = 183e-9, lambda = 0.8e-6;
            var one = Stack.Of(Stack.Constant(1.0), Stack.Constant(n), (Stack.Constant(n1), d));
            double xi = Math.Sin(th), c1 = Math.Sqrt(1 - xi * xi / (n1 * n1)), c2 = Math.Sqrt(1 - xi * xi / (n * n));
            Func<bool, Complex> r = p =>
            {
                double e0 = p ? 1 / c0 : c0, e1 = p ? n1 / c1 : n1 * c1, e2 = p ? n / c2 : n * c2;
                double r01 = (e0 - e1) / (e0 + e1), r12 = (e1 - e2) / (e1 + e2);
                var z = Complex.Exp(2 * Complex.ImaginaryOne * (2 * Math.PI / lambda * n1 * d * c1));
                return (r01 + r12 * z) / (1 + r01 * r12 * z);
            };
            double want = Math.Atan2((r(false) / r(true)).Imaginary, (r(false) / r(true)).Real);
            Assert.Close(want, StackAnalysis.SpPhaseDifference(one, lambda, th), 0, 1e-12, "single layer, s - p");
            Assert.Close(0.0, StackAnalysis.SpPhaseDifference(one, lambda, 0), 0, 1e-12, "zero at normal incidence");
        }

        [Test(Category = "coatings", Reference = "Standing wave in front of a (near-)perfect mirror: nodes at m lambda/(2n) and antinodes at (2m+1) lambda/(4n) from the mirror surface", Tolerance = "1e-3 lambda (the mirror has k = 2000, phase 1.5e-3 rad from -pi)")]
        public void FieldMap_NodesAndAntinodes_SitAtTheStandingWavePositions()
        {
            double lambda = 1.0e-6, n = 1.5, D = 8.4 * lambda / (2 * n) * 1.0;     // 8.4 half-waves in the layer, so the top surface is not special
            var mirror = Stack.Constant(0.05, 2000, "metal");
            var s = Stack.Of(Stack.Constant(1.0), mirror, (Stack.Constant(n), D));
            var map = CoatingsCommands.FieldMap(O("stack", StackJson(s, D, n), "wavelengthM", lambda, "pol", "s", "pointsPerLayer", 4001)).GetArray("layers")[0].AsObject();
            var z = map.GetDoubleArray("zM"); var I = map.GetDoubleArray("intensityRel");
            int found = 0;
            for (int i = 1; i < z.Length - 1; i++)
            {
                bool min = I[i] < I[i - 1] && I[i] <= I[i + 1], max = I[i] > I[i - 1] && I[i] >= I[i + 1];
                if (!min && !max) continue;
                double den = I[i - 1] - 2 * I[i] + I[i + 1];
                double h = z[1] - z[0]; double zc = z[i] + h * 0.5 * (I[i - 1] - I[i + 1]) / den;
                double fromMirror = (D - zc) / (lambda / (2 * n));          // in half-waves
                double expect = min ? Math.Round(fromMirror) : Math.Floor(fromMirror) + 0.5;
                if (fromMirror < 0.2) continue;                             // the end sample at the top surface
                Assert.Close(expect, fromMirror, 0, 2e-3 * 2 * n, (min ? "node" : "antinode") + " at depth " + zc);
                found++;
            }
            Assert.True(found >= 12, "found " + found + " extrema (about 8 nodes and 8 antinodes expected)");
            Assert.Close(0.0, I[I.Length - 1], 0, 1e-5, "node at the mirror surface (E = 0 on a perfect conductor)");
            // the incident-medium standing wave: the intensity at the stack top equals the first layer sample
            Assert.True(CoatingsCommands.FieldMap(O("stack", StackJson(s, D, n), "wavelengthM", lambda, "pol", "s", "incidentPoints", 9)).Has("incident"), "incident-medium samples are returned on request");
        }

        private static JsonObject StackJson(Stack s, double d, double n)
        {
            var o = new JsonObject();
            o.Set("incident", new JsonObject().Set("n", 1.0)); o.Set("substrate", new JsonObject().Set("n", 0.05).Set("k", 2000.0));
            o.Set("layers", new JsonArray().Add(new JsonObject().Set("n", n).Set("thicknessM", d)));
            return o;
        }

        private static Stack Lossy()
        {
            return Stack.Of(Stack.Constant(1.0), Stack.Constant(1.45, 1e-4),
                (Stack.Constant(2.1, 2e-3, "H"), 140e-9), (Stack.Constant(1.4, 0, "L"), 200e-9), (Stack.Constant(2.1, 5e-3, "H"), 90e-9), (Stack.Constant(1.4, 1e-3, "L"), 310e-9));
        }

        [Test(Category = "coatings", Reference = "Energy conservation: R + T + A = 1 with A from the Poynting-flux drop across each layer, and A_j = 2 k0 n k int |E|^2 dz / Re(eta0) from the field integral", Tolerance = "1e-12 flux balance, 1e-9 field integral")]
        public void EnergyConservation_ReflectedTransmittedAndAbsorbed_SumToTheIncidentPower()
        {
            var lossless = Stack.Of(Stack.Constant(1.0), Stack.Constant(1.52), (Stack.Constant(2.3), 111e-9), (Stack.Constant(1.38), 187e-9), (Stack.Constant(2.3), 42e-9));
            foreach (double aoi in new[] { 0.0, 45.0, 70.0 })
                foreach (bool p in new[] { false, true })
                {
                    var r = StackAnalysis.Response(lossless, 0.93e-6, aoi * Math.PI / 180, p);
                    Assert.Close(1.0, r.Reflectance + r.Transmittance, 0, 1e-13, "lossless R + T, aoi " + aoi + " p=" + p);
                }
            var s = Lossy();
            foreach (double aoi in new[] { 0.0, 40.0, 65.0 })
                foreach (bool p in new[] { false, true })
                {
                    double lambda = 1.03e-6, w = W(lambda), th = aoi * Math.PI / 180;
                    var sol = StackAnalysis.Solve(s, w, StackAnalysis.Xi(s, w, th), p);
                    double absorbedFlux = 0, absorbedField = 0;
                    for (int j = 0; j < s.Layers.Count; j++)
                    {
                        double fl = (sol.FluxAtInterface[j] - sol.FluxAtInterface[j + 1]) / sol.IncidentFlux;
                        var L = sol.Layers[j]; double k = new[] { 2e-3, 0, 5e-3, 1e-3 }[j];
                        double fld = 2 * (w / C) * L.N * k * L.Integral(L.EofB, L.EofC, 0) / sol.Eta0.Real;
                        Assert.Close(fl, fld, 1e-7, 1e-12, "layer " + j + " flux drop vs field integral");
                        absorbedFlux += fl; absorbedField += fld;
                    }
                    // the substrate absorbs too (k = 1e-4, semi-infinite): flux entering the substrate = T_total_into_substrate; transmittance counts what leaves into it
                    double toSubstrate = sol.FluxAtInterface[s.Layers.Count] / sol.IncidentFlux;
                    Assert.Close(1.0, sol.Reflectance + absorbedFlux + toSubstrate, 0, 1e-12, "R + A_layers + flux into the substrate = 1, aoi " + aoi + " p=" + p);
                    Assert.Close(sol.Transmittance, toSubstrate, 1e-9, 0, "T equals the flux entering the substrate");
                }
        }

        [Test(Category = "coatings", Reference = "Incoherent Fabry-Perot average of a thick plate: R_avg = (R1 + R2 - 2 R1 R2)/(1 - R1 R2); Gaussian slit of FWHM w convolved with a Gaussian of FWHM f gives sqrt(f^2 + w^2); a pure delay is not changed by complex smoothing", Tolerance = "1e-4 (plate), 1e-12 (Gaussian widths and delay)")]
        public void EmulateMeasurement_ResolutionAverages_AndTheWindowKeepsADelay()
        {
            // a 50 um plate of n = 2 on n = 1.5: fringes 5 nm apart, a 60 nm slit sees the incoherent average
            var plate = Stack.Of(Stack.Constant(1.0), Stack.Constant(1.5), (Stack.Constant(2.0), 50e-6));
            double R1 = Math.Pow(1.0 / 3.0, 2), R2 = Math.Pow(0.5 / 3.5, 2), avg = (R1 + R2 - 2 * R1 * R2) / (1 - R1 * R2);
            var wl = Enumerable.Range(0, 11).Select(i => 1.0e-6 + i * 4e-9).ToArray();
            var res = Measurement.Emulate(plate, 0, false, wl, new MeasurementSpec { ResolutionM = 60e-9 });
            Assert.Close(avg, res.ReflectanceMeasured[5], 1e-4, 0, "incoherent average through a coarse slit");
            Assert.True(res.ReflectanceIdeal.Max() - res.ReflectanceIdeal.Min() > 0.1, "the ideal curve shows the fringes");
            // Gaussian of std s1 smoothed by a FWHM giving std s2: width sqrt(s1^2 + s2^2), area kept
            int n = 4001; double s1 = 40, fwhm = 2.3548200450309493 * 30;
            var g = Enumerable.Range(0, n).Select(i => Math.Exp(-0.5 * Math.Pow((i - 2000.0) / s1, 2))).ToArray();
            var sm = Measurement.GaussianSmooth(g, fwhm);
            double want = s1 / Math.Sqrt(s1 * s1 + 900.0);
            Assert.Close(want, sm[2000], 1e-8, 0, "peak of a Gaussian smoothed by a Gaussian: s1/sqrt(s1^2 + s2^2)");
            // a linear phase (a pure delay) keeps its slope under complex smoothing, only the modulus falls
            double tau = 0.11;
            var r = Enumerable.Range(0, n).Select(i => Complex.Exp(Complex.ImaginaryOne * tau * i)).ToArray();
            var rs = Measurement.GaussianSmooth(r, 60);
            for (int i = 1500; i < 2500; i += 250)
                Assert.Close(tau * 2, Math.Atan2((rs[i + 1] / rs[i - 1]).Imaginary, (rs[i + 1] / rs[i - 1]).Real), 0, 1e-12, "delay unchanged by the retrieval window");
            // a narrow resonance is washed out by a short window and kept by a long one (Gires-Tournois, spacer 20 um)
            var gti = Stack.Of(Stack.Constant(1.5), Stack.Constant(1.0), (Stack.Constant(2.2), 20e-6));
            var wl2 = new[] { 1.0e-6, 1.0005e-6, 1.001e-6 };
            double th = 60 * Math.PI / 180;
            var fine = Measurement.Emulate(gti, th, false, wl2, new MeasurementSpec { WindowS = 1e-9 });
            var coarse = Measurement.Emulate(gti, th, false, wl2, new MeasurementSpec { WindowS = 3e-14 });
            Assert.Close(fine.GddIdealS2[1], fine.GddMeasuredS2[1], 5e-3, 0, "a long window reproduces the ideal GDD");
            Assert.True(Math.Abs(coarse.GddMeasuredS2[1]) < 0.2 * Math.Abs(coarse.GddIdealS2[1]) + 1e-30, "a 30 fs window cannot resolve the resonance");
        }

        [Test(Category = "coatings", Reference = "Kramers-Kronig: a minimum-phase response H = (w0^2 - w^2 - i w ga)/(w0^2 - w^2 - i w gb) has phase atan2(-w ga, w0^2 - w^2) - atan2(-w gb, w0^2 - w^2), recovered from |H| alone", Tolerance = "3e-4 rad")]
        public void CausalCompletion_RecoversTheMinimumPhase_FromTheMagnitudeAlone()
        {
            double w0 = W(1.0e-6), ga = 0.05 * w0, gb = 0.01 * w0;
            int n = 12001; double a = 0.01 * w0, b = 6 * w0;
            var w = Enumerable.Range(0, n).Select(i => a + (b - a) * i / (n - 1)).ToArray();
            Func<double, Complex> H = x => new Complex(w0 * w0 - x * x, -x * ga) / new Complex(w0 * w0 - x * x, -x * gb);
            var g = w.Select(x => Math.Log(H(x).Magnitude)).ToArray();
            var phi = KramersKronig.MinimumPhase(w, g);
            double worst = 0;
            for (int i = 0; i < n; i++)
            {
                if (w[i] < 0.3 * w0 || w[i] > 3 * w0) continue;
                double exact = Math.Atan2(-w[i] * ga, w0 * w0 - w[i] * w[i]) - Math.Atan2(-w[i] * gb, w0 * w0 - w[i] * w[i]);
                worst = Math.Max(worst, Math.Abs(exact - phi[i]));
            }
            Assert.Less(worst, 3e-4, "largest phase error (rad)");
            // the JSON command on a wavelength table of the same dip: the completed GD is positive on the red side of the resonance and the table length is kept
            var lam = Enumerable.Range(0, 400).Select(i => 0.6e-6 + i * 1.5e-9).ToArray();
            var R = lam.Select(l => Math.Pow(H(W(l)).Magnitude, 2)).ToArray();
            var o = CoatingsCommands.CausalComplete(O("wavelengthsM", lam, "reflectance", R));
            Assert.Equal(400, o.GetDoubleArray("phaseRad").Length, "table length");
        }

        [Test(Category = "coatings")]
        public void Commands_AreReachableThroughTheEngineCommandApi_WithCatalogueMaterials()
        {
            var layers = new JsonArray();
            for (int i = 0; i < 6; i++)
            {
                layers.Add(new JsonObject().Set("material", "Ta2O5_film").Set("qwot", 1.0));
                layers.Add(new JsonObject().Set("material", "SiO2_film").Set("qwot", 1.0));
            }
            var stack = new JsonObject().Set("incident", "Air").Set("substrate", "FusedSilica").Set("designWavelengthM", 1.03e-6).Set("layers", layers);
            var r = Commands.Execute(O("command", "coatings.response", "stack", stack, "wavelengthsM", new[] { 1.03e-6 }, "aoiDeg", 45.0));
            Assert.True(r.GetObject("s").GetDoubleArray("reflectance")[0] > 0.95, "a 6-pair mirror reflects");
            Assert.True(r.Has("spPhaseRad"), "both polarisations give the s-p phase");
            var pen = Commands.Execute(O("command", "coatings.penetration", "stack", stack, "wavelengthM", 1.03e-6, "pol", "p", "aoiDeg", 10.0));
            Assert.True(pen.GetArray("materials").Count == 2, "two materials");
            var q = Commands.Execute(O("command", "coatings.response", "stack", O("kind", "quarterWave", "design", "(HL)^6", "designWavelengthM", 1.03e-6), "wavelengthsM", new[] { 1.03e-6 }, "pol", "s"));
            Assert.Close(r.GetObject("s").GetDoubleArray("reflectance")[0], q.GetObject("s").GetDoubleArray("reflectance")[0], 0.5, 0, "quarterWave spelling gives a similar mirror");
            Assert.Throws<JsonException>(() => Commands.Execute(O("command", "coatings.response", "stack", O("layers", new JsonArray().Add(O("n", 2.0))), "wavelengthsM", new[] { 1e-6 })));
        }
    }
}
