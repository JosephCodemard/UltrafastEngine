// CoatingFdtdVectorTests.cs -- Level 3 at oblique incidence and with two polarisations (plugins/coatings/src/Fdtd1DVector.cs).
// References: Fdtd1D at normal incidence; the Fresnel coefficients and the transfer matrix (core ThinFilm) for linear light; an index-matched Kerr layer
// lit at 45 deg (one travelling wave): B = (omega / c) n2 I L / cos theta and the ellipse rotation B sin(2 chi) / 3 (Boyd, Nonlinear Optics, sec. 4.2);
// the Level 1 Jones weights and the Level 2 Berreman solution on a mirror.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Numerics;
using UltrafastEngine.Plugins.Coatings;
using UltrafastEngine.Serialization;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Coatings: the vector FDTD (Level 3 at oblique incidence, two polarisations)")]
    public class CoatingFdtdVectorTests
    {
        private const double Lam = 1030e-9;
        private const double C = PhysicalConstants.SpeedOfLightMPerS;

        private static JsonObject With(JsonObject r, params object[] extra)
        {
            for (int i = 0; i < extra.Length; i += 2) foreach (var kv in O((string)extra[i], extra[i + 1])) r.Set(kv.Key, kv.Value);
            return r;
        }

        private static NonlinearProblem Problem(JsonObject req) => NonlinearProblem.FromJson(req, true);

        private static double Difference(Complex[] a, Complex[] b) => a.Zip(b, (x, y) => (x - y).Magnitude).Max() / b.Max(z => z.Magnitude);

        [Test(Category = "coatings", Reference = "the one-component lattice Fdtd1D at normal incidence, Kerr and K-photon carriers on a 6-layer stack; p light at 0 deg (the Ex, Hy lattice) equals it too", Tolerance = "1e-12 of the peak field")]
        public void NormalIncidence_EqualsTheOneComponentLattice()
        {
            var car = O("material", "H", "order", 3, "sigmaK", 2e-38, "neutralDensityM3", 2e28, "effectiveMass", 0.5);
            var req = With(CoatingValidationTests.Req(CoatingValidationTests.QwStack(6), 30, 3e16), "carriers", car);
            var a = Fdtd1D.Run(Problem(req));
            var b = Fdtd1DVector.Run(Problem(req));
            var p = Fdtd1DVector.Run(Problem(With(req, "pol", "p")));
            double ds = Difference(b.Reflected, a.Reflected), dp = Difference(p.Reflected, a.Reflected);
            Console.WriteLine($"    s {ds:E2}, p {dp:E2}; B {a.Values["bRad"]:E4}, density {a.Values["meanCarrierDensityM3"]:E3}");
            Assert.Less(ds, 1e-12, "s");
            Assert.Less(dp, 1e-12, "p");
            Assert.Close(a.Values["meanCarrierDensityM3"], p.Values["meanCarrierDensityM3"], 1e-12, 0, "density");
        }

        [Test(Category = "coatings", Reference = "Fresnel coefficients of a bare surface (n 1 on n 1.45) at 30 and 45 deg, and Brewster's angle atan(1.45) where r_p = 0", Tolerance = "|r_FDTD - r| <= 1e-10 (s and p: measured at rounding level); |r_p| <= 1e-6 at Brewster")]
        public void BareSurface_HasTheFresnelCoefficients()
        {
            var st = O("incident", O("n", 1.0), "substrate", O("n", 1.45), "layers", new JsonArray());
            foreach (double aoi in new[] { 30.0, 45.0 })
                foreach (var pol in new[] { "s", "p" })
                {
                    var (w, rf, rt, err, run) = Fdtd1DVector.LinearCheck(Problem(With(CoatingValidationTests.Req(st, 20, 1e9), "aoiDeg", aoi, "pol", pol)));
                    Console.WriteLine($"    {aoi} deg {pol}: max error {err:E2}, R + T - 1 = {run.Values["energyBalance"]:E1}");
                    Assert.Less(err, 1e-10, aoi + " " + pol);
                    Assert.Less(Math.Abs(run.Values["energyBalance"]), 1e-8, "energy " + aoi + " " + pol);
                }
            var b = Fdtd1DVector.LinearCheck(Problem(With(CoatingValidationTests.Req(st, 20, 1e9), "aoiDeg", Math.Atan(1.45) * 180 / Math.PI, "pol", "p")));
            double r = b.fdtd.Max(z => z.Magnitude);
            Console.WriteLine($"    Brewster: |r_p| {r:E2}");
            Assert.Less(r, 1e-6, "Brewster");
        }

        /// <summary>The stack with every layer sized to (m + 0.001) / 0.95 cells of c dt / sqrt(n^2 - xi^2) at 96 cells per wavelength, so that each
        /// refinement by 2 doubles the cells of every layer and keeps its Courant number. The lattice takes floor(0.95 q d / (c dt)) cells: with arbitrary
        /// thicknesses the Courant numbers change with the resolution and the error constant (1 - S^2) with them.</summary>
        private static JsonObject SameCourantNumbers(JsonObject stack, double aoiDeg)
        {
            var st = Stack.FromJson(stack); double xi = Math.Sin(aoiDeg * Math.PI / 180), wc = 2 * Math.PI * C / Lam;
            var layers = new JsonArray(st.Layers.Select(l =>
            {
                double n = l.Material.IndexAt(wc), cell = Lam / 96 / Math.Sqrt(n * n - xi * xi), m = Math.Floor(0.95 * l.ThicknessM / cell);
                return (JsonValue)O("n", n, "thicknessM", (m + 0.001) / 0.95 * cell);
            }).ToArray());
            return O("incident", O("n", 1.0), "substrate", O("n", 1.45), "layers", layers);
        }

        [Test(Category = "coatings", Reference = "the transfer matrix (core ThinFilm) of a 20-layer mirror and a Gires-Tournois mirror at 45 deg, s and p: second-order convergence in the cell size at unchanged Courant numbers (3000 fs window for the ring-down); R + T = 1", Tolerance = "error ratio 4 +- 0.4 from 96 to 192 cells per wavelength; energy 1e-8")]
        public void ObliqueStacks_ConvergeToTheTransferMatrix_AtSecondOrder()
        {
            var ratios = new List<(string what, double ratio)>();
            foreach (var (name, st) in new[] { ("20 layers", CoatingValidationTests.QwStack(20, 1150e-9)), ("Gires-Tournois", CoatingValidationTests.Gti()) })
                foreach (var pol in new[] { "s", "p" })
                {
                    var errs = new List<double>();
                    var sized = SameCourantNumbers(st, 45);
                    foreach (int ppw in new[] { 96, 192 })
                    {
                        var (w, rf, rt, err, run) = Fdtd1DVector.LinearCheck(Problem(With(CoatingValidationTests.Req(sized, 20, 1e9, ppw), "aoiDeg", 45.0, "pol", pol, "grid", O("windowFs", 3000.0))));
                        errs.Add(err);
                        Assert.Less(Math.Abs(run.Values["energyBalance"]), 1e-8, name + " " + pol + " energy");
                    }
                    Console.WriteLine($"    {name} {pol}: error {errs[0]:E2} -> {errs[1]:E2}, ratio {errs[0] / errs[1]:F3}");
                    ratios.Add((name + " " + pol, errs[0] / errs[1]));
                }
            foreach (var (what, ratio) in ratios) Assert.Close(4, ratio, 0, 0.4, what + ": error ratio");
        }

        private static JsonObject Matched(double intensity) => CoatingValidationTests.Req(
            O("incident", O("n", 1.45), "substrate", O("n", 1.45), "layers", A(O("n", 1.45, "name", "H", "thicknessM", 3e-6))), 100, intensity);

        private static (Complex p, Complex s) AtPeak(Complex[] p, Complex[] s)
        {
            int j = 0; for (int i = 1; i < p.Length; i++) if (p[i].Magnitude > p[j].Magnitude) j = i;
            return (p[j], s[j]);
        }

        [Test(Category = "coatings", Reference = "an index-matched Kerr layer at 45 deg in transmission (one travelling wave): B_s = B_p = (omega / c) n2 I L / cos theta, and elliptical light turns by B sin(2 chi) / 3 (Boyd sec. 4.2), at B = 5e-3 rad (first order in n2 I)", Tolerance = "2e-3 relative")]
        public void MatchedKerrLayer_HasTheSlantPathPhaseAndTheEllipseRotation()
        {
            double I = 3e14, n2 = 7e-19, L = 3e-6, wc = 2 * Math.PI * C / Lam;
            double expected = wc / C * n2 * I * L / Math.Cos(Math.PI / 4);
            foreach (var pol in new[] { "s", "p" })
            {
                var o = Fdtd1DVector.Run(Problem(With(Matched(I), "aoiDeg", 45.0, "pol", pol)));
                double b = NonlinearProblem.BAtPeak(o.Transmitted, o.TransmittedReference);
                Console.WriteLine($"    {pol}: B {b:E5}, expected {expected:E5}");
                Assert.Close(expected, b, 2e-3, 0, "B " + pol);
            }
            double chi = Math.PI / 8;
            var two = Fdtd1DVector.Run(Problem(With(Matched(I), "aoiDeg", 45.0, "polarization", O("p", new[] { Math.Cos(chi), 0.0 }, "s", new[] { 0.0, Math.Sin(chi) }))));
            double Axis((Complex p, Complex s) e) => 0.5 * Math.Atan2(2 * (e.p * Complex.Conjugate(e.s)).Real, e.p.Magnitude * e.p.Magnitude - e.s.Magnitude * e.s.Magnitude);
            double turn = Axis(AtPeak(two.TransmittedP, two.Transmitted)) - Axis(AtPeak(two.TransmittedReferenceP, two.TransmittedReference));
            double want = expected * Math.Sin(2 * chi) / 3;
            Console.WriteLine($"    elliptical: axis turns {turn:E5}, B sin(2 chi) / 3 = {want:E5}; field iterations {two.Values["fieldIterationsMax"]}");
            Assert.Close(want, Math.Abs(turn), 2e-3, 0, "rotation");
        }

        [Test(Category = "coatings", Reference = "rotational symmetry at normal incidence: circular light reflected by a Kerr mirror stays circular (equal s and p, 90 degrees apart), with 2/3 of the linear B", Tolerance = "1e-6; 1e-2 on the ratio")]
        public void CircularLight_AtNormalIncidence_StaysCircular()
        {
            var st = CoatingValidationTests.QwStack(6);
            double s = 1 / Math.Sqrt(2);
            var req = CoatingValidationTests.Req(st, 100, 3e15);
            var lin = Fdtd1D.Run(Problem(req));
            var o = Fdtd1DVector.Run(Problem(With(req, "polarization", O("s", new[] { s, 0.0 }, "p", new[] { 0.0, s }))));
            double peak = o.Reflected.Max(z => z.Magnitude);
            double d = o.Reflected.Zip(o.ReflectedP, (a, b) => (b - Complex.ImaginaryOne * a).Magnitude).Max() / peak;
            Console.WriteLine($"    |p - i s| / peak = {d:E2}; B circular / linear {o.Values["bRad"] / lin.Values["bRad"]:F5}");
            Assert.Less(d, 1e-6, "circular stays circular");
            Assert.Close(2.0 / 3, o.Values["bRad"] / lin.Values["bRad"], 1e-2, 0, "2/3");
        }

        [Test(Category = "coatings", Reference = "a 20-layer mirror at 45 deg, B about 3e-3 rad, s, p and elliptical light: the FDTD against the Level 1 Jones weights and the Level 2 Berreman solution; the Kerr run's energy budget, which closes at second order in the cell size, not exactly: at 192 cells per wavelength for s and p, at 384 for elliptical light (1.1e-7 at 96 and 2.6e-8 at 192)", Tolerance = "3 % of the phase; energy 1e-8")]
        public void ObliqueMirror_AgreesWithLevelsOneAndTwo()
        {
            var st = CoatingValidationTests.QwStack(20, 1150e-9);
            const double I = 3e15;
            foreach (var (what, pol) in new (string, JsonObject)[] { ("s", O("s", new[] { 1.0, 0.0 })), ("p", O("p", new[] { 1.0, 0.0 })), ("elliptical", O("s", new[] { 0.7, 0.0 }, "p", new[] { 0.5, 0.5 })) })
            {
                var req = With(CoatingValidationTests.Req(st, 300, I), "aoiDeg", 45.0, "polarization", pol);
                var pr = Problem(req);
                var l3 = Fdtd1DVector.Run(pr);
                var l2 = QuasiStaticTmm.Run(Problem(req), 32);
                var w = CoatingNonlinearity.JonesWeights(pr.Stack.Incident, pr.Stack.Substrate, pr.Stack.Layers, new CoatingLaws { N2 = pr.N2 }, pr.ThetaRad, pr.OmegaC, new[] { pr.OmegaC });
                var a = new[] { pr.PolS * Math.Sqrt(I), pr.PolP * Math.Sqrt(I) };
                double[] One()
                {
                    var b = new double[2];
                    for (int c = 0; c < 2; c++)
                    {
                        if (a[c] == Complex.Zero) continue;
                        Complex sum = 0;
                        foreach (var t in w.Terms.Where(x => x.Output == c))
                            sum += t.Carrier * Complex.Pow(a[0], t.M.S) * Complex.Pow(a[1], t.M.P) * Complex.Pow(Complex.Conjugate(a[0]), t.M.SConj) * Complex.Pow(Complex.Conjugate(a[1]), t.M.PConj);
                        b[c] = 2 * Math.PI / Lam * (sum / a[c]).Real;
                    }
                    return b;
                }
                var one = One();
                var comps = pr.TwoPolarisations
                    ? new[] { (0, l3.Reflected, l3.Reference, l2.Reflected, l2.Reference), (1, l3.ReflectedP, l3.ReferenceP, l2.ReflectedP, l2.ReferenceP) }
                    : new[] { (pr.IsP ? 1 : 0, l3.Reflected, l3.Reference, l2.Reflected, l2.Reference) };
                foreach (var (c, f, fr, q, qr) in comps)
                {
                    double b3 = NonlinearProblem.BAtPeak(f, fr), b2 = NonlinearProblem.BAtPeak(q, qr);
                    Console.WriteLine($"    {what} [{(c == 0 ? "s" : "p")}]: B level 1 {one[c]:E4}, level 2 {b2:E4}, level 3 {b3:E4}");
                    Assert.Close(b3, one[c], 0.03, 0, what + " Level 1");
                    Assert.Close(b3, b2, 0.03, 0, what + " Level 2");
                }
                var fine = Fdtd1DVector.Run(Problem(With(req, "pointsPerWavelength", 192)));
                Console.WriteLine($"    {what}: energy {l3.Values["energyBalance"]:E2} at 96, {fine.Values["energyBalance"]:E2} at 192 cells per wavelength, {l3.Seconds:F1} s");
                if (pr.TwoPolarisations)   // the coupled s-p Kerr run needs a finer lattice for the same budget
                {
                    fine = Fdtd1DVector.Run(Problem(With(req, "pointsPerWavelength", 384)));
                    Console.WriteLine($"    {what}: energy {fine.Values["energyBalance"]:E2} at 384 cells per wavelength, {fine.Seconds:F1} s");
                }
                Assert.Less(Math.Abs(fine.Values["energyBalance"]), 1e-8, what + " energy");
            }
        }

        [Test(Category = "coatings", Reference = "the energy budget of K-photon carriers at 45 deg with s and p light (Poynting: reflected + transmitted + absorbed = incident)", Tolerance = "1e-5 of the incident energy at 192 cells per wavelength (second order, as the one-component lattice); absorbed = ionisation energy + Drude current work within 5 %")]
        public void ObliqueCarriers_CloseTheEnergyBudget()
        {
            var car = O("material", "H", "order", 3, "sigmaK", 2e-38, "neutralDensityM3", 2e28, "effectiveMass", 0.5);
            var req = With(CoatingValidationTests.Req(CoatingValidationTests.QwStack(6, 1150e-9), 100, 3e16), "carriers", car, "aoiDeg", 45.0,
                "polarization", O("s", new[] { 0.6, 0.0 }, "p", new[] { 0.8, 0.0 }), "pointsPerWavelength", 192);
            var o = Fdtd1DVector.Run(Problem(req), kerr: false);
            Console.WriteLine($"    absorbed {o.Values["absorbedFluenceJM2"]:E3}, ionisation {o.Values["ionisationFluenceJM2"]:E3}, balance {o.Values["energyBalance"]:E1}");
            Assert.Greater(o.AbsorbedFraction, 1e-4, "absorption acts");
            Assert.Less(Math.Abs(o.Values["energyBalance"]), 1e-5, "budget");
            // the electrons are born at rest and driven by the field: their Drude current takes energy on top of the ionisation energy
            double drude = o.Values["drudeAbsorbedFluenceJM2"];
            Console.WriteLine($"    Drude {drude:E3}");
            Assert.Close(o.Values["ionisationFluenceJM2"] + drude, o.Values["absorbedFluenceJM2"], 0.05, 0, "ionisation + Drude");
        }

        [Test(Category = "coatings", Reference = "an evanescent layer has no propagating wave in (z, t'): refused, as are film laws", Tolerance = "messages")]
        public void EvanescentLayersAndFilmLaws_AreRefused()
        {
            var st = O("incident", O("n", 1.45), "substrate", O("n", 1.45), "layers", A(O("n", 1.0, "name", "H", "thicknessM", 300e-9)));
            string Refusal(JsonObject req) { try { Commands.Execute(req); return ""; } catch (JsonException e) { return e.Message; } }
            var req1 = With(CoatingValidationTests.Req(st, 100, 1e14), "aoiDeg", 60.0, "command", "coatings.fdtd");
            string m = Refusal(req1);
            Assert.True(m.Contains("evanescent"), m);
            var req2 = With(CoatingValidationTests.Req(CoatingValidationTests.QwStack(2), 100, 1e14), "command", "coatings.fdtd", "n4M4PerW2", O("H", 1e-36));
            m = Refusal(req2);
            Assert.True(m.Contains("n4M4PerW2"), m);
        }
    }
}
