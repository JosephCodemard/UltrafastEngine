// CarriedProfileTests.cs -- thin elements acting on a carried transverse profile: the beam area a transform's nonlinear operators
// take from the profile (peak-intensity convention, I0 = P / A, as every beam model), the power of a curved refracting interface on
// the profile (the same curvature as the tracked Gaussian beam), and the Level 1 coating operator as a pointwise thin screen on the profile (S3.2; marks
// the profile not exact only when an explicit area is given).
// Analytic references: I0 = 2 P / (pi w^2) for a Gaussian of 1/e^2 radius w, so the on-axis B of a thin Kerr layer is
// k0 n2 L P / (pi w^2 / 2); the paraxial refracting surface 1/q2_hat = 1/q1_hat - (n2 - n1) / R (reduced q_hat = q / n), so a flat
// wavefront leaves with radius R_w = -n2 R / (n2 - n1).
using System;
using System.Linq;
using UltrafastEngine.Engine;
using UltrafastEngine.Plugins.Fitting;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Specs;
using UltrafastEngine.Systems;
using UltrafastEngine.Transverse;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Carried transverse profile through thin elements (area convention, curved interface, coating)")]
    public class CarriedProfileTests
    {
        private const double Lam = 1030e-9, W0 = 0.5e-3, N2L = 2.5e-23;

        private static ElementRecord Rec(RunResult r, string id) => r.Records.First(x => x.Id == id);
        private static JsonObject Peak(double p) => O("shape", "gaussian", "centerWavelengthM", Lam, "durationFwhmS", 100e-15, "peakPowerW", p);
        private static RunSpec Run(double p) => Spec(Peak(p), O("grid", O("auto", false, "n", 4096, "windowS", 10e-12), "physics", O("selfSteepening", false, "raman", false)));
        private static JsonObject Grid(string model) => model == "radial"
            ? O("model", "radial", "points", 128, "radiusM", 4 * W0, "spectralSamples", 1)
            : O("model", "cartesian", "nx", 128, "ny", 128, "halfWidthM", 4 * W0, "spectralSamples", 1);
        private static JsonObject Source(string model) { var g = Grid(model); g.Set("initialProfile", O("kind", "gaussian", "radiusM", W0)); return O("id", "src", "type", "gap", "lengthM", 0.0, "material", "Vacuum", "transverse", g); }
        private static JsonObject Kerr(JsonObject op) { var o = O("id", "k", "type", "transform"); o.Set("operators", A(op)); return o; }

        [Test(Category = "transform", Reference = "peak intensity of a Gaussian beam I0 = 2 P / (pi w^2) (Siegman, Lasers, ch. 17), so the on-axis B of a thin Kerr layer is k0 n2 L P / (pi w^2 / 2); the same as with beamRadiusM (the beam models' convention); SPM rms width of a Gaussian pulse, dw^2 = dw0^2 (1 + 4 B^2 / (3 sqrt 3)) (Agrawal, Nonlinear Fiber Optics, eq. 4.1.13), averaged over B uniform in [0, B0] for the Gaussian beam: dw0^2 (1 + 4 B0^2 / (9 sqrt 3))", Tolerance = "1e-4 relative (radial: on-axis value from the Hankel coefficients; cartesian: the grid point on the axis); rms spectral widths squared 1e-4 (measured 4e-6 on the axis, 2e-6 for the beam)")]
        public void KerrOperator_WithACarriedGaussianProfile_GivesTheOnAxisPeakB_AsWithTheBeamRadius()
        {
            double aPeak = Math.PI * W0 * W0 / 2, k0 = W(Lam) / C, p0 = 1.0 * aPeak / (k0 * N2L), bExpected = k0 * N2L * p0 / aPeak;
            var given = Go(Sys(Kerr(O("kind", "kerr", "n2LeffM3PerW", N2L, "beamRadiusM", W0, "selfSteepening", false))), Run(p0));
            Assert.Close(bExpected, Rec(given, "k").BIntegralRad, 1e-6, 0, "B with beamRadiusM = k0 n2 L I0");
            foreach (var model in new[] { "radial", "cartesian" })
            {
                var carried = Go(Sys(Source(model), Kerr(O("kind", "kerr", "n2LeffM3PerW", N2L, "selfSteepening", false))), Run(p0));
                Assert.True(Rec(carried, "k").Notes.Any(n => n.Contains("carried transverse profile")), "the area came from the profile");
                double b = Rec(carried, "k").BIntegralRad;
                Console.WriteLine("  " + model + ": B carried = " + b.ToString("G8") + ", B with beamRadiusM = " + Rec(given, "k").BIntegralRad.ToString("G8") + ", analytic = " + bExpected.ToString("G8") + ", ratio " + (b / bExpected).ToString("G6"));
                Assert.Close(bExpected, b, 1e-4, 0, model + ": on-axis B with the carried profile = k0 n2 L I0");
                double area = BeamArea.ProfileArea(Go(Sys(Source(model)), Run(p0)).Output);
                Assert.Close(aPeak, area, 1e-4, 0, model + ": profile area = pi w^2 / 2 (peak-intensity convention)");
                // the pointwise screen (S3.2): the beam-integrated spectrum is that of intensities I(r) <= I0, narrower than the beamRadiusM run (one
                // intensity, the on-axis one), with the same energy
                Assert.Close(given.Output.TotalEnergyJ(), carried.Output.TotalEnergyJ(), 1e-8, 0, model + ": energy (the default adaptive tolerance 1e-6 leaves 3e-9)");
                Assert.Less(RmsSpectralWidth(carried.Output), RmsSpectralWidth(given.Output), model + ": the beam-integrated spectrum is narrower than the on-axis one");
                // analytic: SPM of a transform-limited Gaussian pulse gives rms width^2 = dw0^2 (1 + 4 B^2 / (3 sqrt 3)) (Agrawal, Nonlinear Fiber Optics,
                // eq. 4.1.13); the Gaussian beam's energy is uniform in u = I / I0 (2 pi r dr I = (pi w^2 / 2) I0 du), so the beam-integrated spectrum is
                // the average of the 1-D spectra over B uniform in [0, B0] and its rms width^2 = dw0^2 (1 + 4 B0^2 / (9 sqrt 3))
                double dw0 = RmsSpectralWidth(Go(Sys(Source(model)), Run(p0)).Output), b0 = bExpected;
                double axis2 = Math.Pow(RmsSpectralWidth(given.Output) / dw0, 2), beam2 = Math.Pow(RmsSpectralWidth(carried.Output) / dw0, 2);
                double axisRef = 1 + 4 * b0 * b0 / (3 * Math.Sqrt(3)), beamRef = 1 + 4 * b0 * b0 / (9 * Math.Sqrt(3));
                Console.WriteLine("  " + model + ": (rms / rms0)^2 on axis " + axis2.ToString("G8") + " (analytic " + axisRef.ToString("G8") + "), beam-integrated " + beam2.ToString("G8") + " (analytic " + beamRef.ToString("G8") + ")");
                Assert.Close(axisRef, axis2, 1e-4, 0, model + ": 1-D SPM rms width");
                Assert.Close(beamRef, beam2, 1e-4, 0, model + ": beam-integrated rms width = average over B uniform in [0, B0]");
            }
        }

        [Test(Category = "transverse", Reference = "paraxial refracting surface (reduced ABCD [[1, 0], [-(n2 - n1) / R, 1]], Siegman, Lasers, ch. 15): a flat wavefront leaves with radius R_w = -n2 R / (n2 - n1); the carried profile's quadratic phase n2 k0 r^2 / (2 R_w) equals the tracked beam's curvature", Tolerance = "1e-6 relative (exact quadratic phase; least-squares fit inside the 1/e^2 radius)")]
        public void RefractingInterface_WithARadius_CurvesTheCarriedProfileLikeTheTrackedBeam()
        {
            double n1 = 1.0, n2 = 1.5, R = 0.2, k0 = W(Lam) / C;
            foreach (var model in new[] { "radial", "cartesian" })
            {
                var s = O("format", "ultrafast-system", "name", "curved interface", "materials", O("glass", FlatMaterial(0, n2)));
                s.Set("elements", A(Source(model), O("id", "s1", "type", "interface", "before", "Vacuum", "after", "glass", "radiusOfCurvatureM", R)));
                var r = Go(SystemDescription.FromJson(s), Spec(Gauss(Lam, 100e-15, 1e-9), O("inputBeam", O("kind", "gaussian", "w0M", W0))));
                double expected = -n2 * R / (n2 - n1);
                Assert.Close(expected, Rec(r, "s1").Values["trackedCurvatureXM"], 1e-9, 0, model + ": tracked beam curvature after the surface");
                var p = r.Output.Profile; var B = p.Basis; int nf = p.Omega.Length, f = p.MainSample;
                double kw = k0 * p.Omega[f] / W(Lam);
                int axis = Enumerable.Range(0, B.M).OrderBy(m => B.Radius[m]).First();
                // weighted least squares phi = a + c2 r^2 (the radial grid has no point on the axis)
                double s0 = 0, sx = 0, sy = 0, sxx = 0, sxy = 0;
                for (int m = 0; m < B.M; m++)
                {
                    double r2 = B.Radius[m] * B.Radius[m];
                    if (r2 > W0 * W0 || (B is CartesianBasis && B.Y[m] != 0)) continue;
                    double ph = (p.Data[m * nf + f] / p.Data[axis * nf + f]).Phase, wgt = Math.Exp(-2 * r2 / (W0 * W0));
                    s0 += wgt; sx += wgt * r2; sy += wgt * ph; sxx += wgt * r2 * r2; sxy += wgt * r2 * ph;
                }
                double c2 = (s0 * sxy - sx * sy) / (s0 * sxx - sx * sx), rProfile = n2 * kw / (2 * c2);
                Console.WriteLine("  " + model + ": profile R_w = " + rProfile.ToString("G8") + " m, tracked " + Rec(r, "s1").Values["trackedCurvatureXM"].ToString("G8") + " m, analytic " + expected.ToString("G8") + " m");
                Assert.Close(expected, rProfile, 1e-6, 0, model + ": carried profile's wavefront radius after the surface");
            }
        }

        [Test(Category = "transform", Reference = "definition: without an explicit area the Level 1 coating operator runs as a pointwise thin screen on an exact carried profile (the profile stays exact, origin = the operator's element); with an explicit area (beamRadiusM) it applies one Kerr phase to the whole beam and marks the profile not exact, with a note")]
        public void CoatingOperator_KeepsTheCarriedProfileExact_UnlessTheAreaIsGiven()
        {
            var op = O("kind", "coating", "gammaTable", O("wavelengthsNm", new[] { 1030.0 }, "n2LeffM3PerW", new[] { N2L }), "selfSteepening", false);
            var r = Go(Sys(Source("radial"), Kerr(op)), Run(1e8));
            Assert.True(r.Output.Profile != null && r.Output.Profile.Exact && r.Output.Profile.Origin == "k", "the profile stays exact after the pointwise screen");
            Assert.True(Rec(r, "k").Notes.Any(n => n.Contains("pointwise thin screen")), "a note names the pointwise screen");
            var op2 = O("kind", "coating", "gammaTable", O("wavelengthsNm", new[] { 1030.0 }, "n2LeffM3PerW", new[] { N2L }), "selfSteepening", false, "beamRadiusM", W0);
            var r2 = Go(Sys(Source("radial"), Kerr(op2)), Run(1e8));
            Assert.False(r2.Output.Profile.Exact, "with an explicit area the profile is marked not exact");
            Assert.True(Rec(r2, "k").Notes.Any(n => n.Contains("coating Kerr lens")), "a note says the coating Kerr lens is not applied to the profile");
            // without a profile nothing is flagged and no note is added
            var r1 = Go(Sys(Kerr(O("kind", "coating", "gammaTable", O("wavelengthsNm", new[] { 1030.0 }, "n2LeffM3PerW", new[] { N2L }), "selfSteepening", false, "beamRadiusM", W0))), Run(1e8));
            Assert.False(Rec(r1, "k").Notes.Any(n => n.Contains("coating Kerr lens")), "no note on a 1-D beam");
        }
    }
}
