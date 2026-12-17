// FaceScreenTests.cs -- curved faces and conic mirrors as sag phase screens on the transverse field (Transverse/FaceScreen.cs): the screen
// against the thin-lens phase, the mirror sign against f = R / 2, a spatial bulk element with curved faces against the tracked Gaussian beam
// (with and without a carried profile: no double focusing), the thick lens's exit wavefront against its back focal length, Bor's pulse-front
// delay, the spherical aberration of the screen, flat faces unchanged, and the glass thickness t(r) / d that scales n2 in a nonlinear piece.
// Analytic references, computed here: sphere sag R - sqrt(R^2 - r^2) = r^2 / (2R) (1 + r^2 / (4 R^2) + ...); paraboloid sag r^2 / (2R) exactly;
// thick lens BFL = f (1 - P1 d / n) (Hecht 6.1); pulse-front delay r^2 lambda (-dn/dlambda) / (2 c f (n - 1)) (Bor, Opt. Lett. 14, 119 (1989));
// Seidel spherical aberration of a refracting surface S_I = -A^2 h Delta(u / n) (Born & Wolf 5.3; Welford, Aberrations of Optical Systems, 7.3).

using System;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Engine;
using UltrafastEngine.Materials;
using UltrafastEngine.Numerics;
using UltrafastEngine.Optics;
using UltrafastEngine.Physics;
using UltrafastEngine.Pulses;
using UltrafastEngine.Serialization;
using UltrafastEngine.Specs;
using UltrafastEngine.Systems;
using UltrafastEngine.Transverse;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Curved faces and conic mirrors as sag phase screens on the transverse field; glass thickness profile for n2")]
    public class FaceScreenTests
    {
        private const double Lam = 1030e-9;
        private static double K0 => W(Lam) / C;

        private static SystemDescription SysM(params JsonObject[] elements)
        {
            var o = O("format", "ultrafast-system", "version", 2, "name", "face screens", "materials", O("glass", FlatMaterial(0, 1.5), "kerrglass", FlatMaterial(3e-20, 1.5)));
            o.Set("elements", new JsonArray(elements));
            return SystemDescription.FromJson(o);
        }

        /// <summary>A zero-length spatial source: an exact Gaussian profile of 1/e^2 radius w at its waist.</summary>
        private static JsonObject Source(double w, int points, double radius) =>
            O("id", "src", "type", "gap", "lengthM", 0.0, "material", "Vacuum", "transverse", O("model", "radial", "points", points, "radiusM", radius, "spectralSamples", 1, "initialProfile", O("kind", "gaussian", "radiusM", w)));
        private static JsonObject Radial(int points, double radius) => O("model", "radial", "points", points, "radiusM", radius, "spectralSamples", 1);

        private static TransverseProfile Flat(ITransverseBasis b, params double[] omegas)
        {
            var d = new Complex[b.M * omegas.Length];
            for (int i = 0; i < d.Length; i++) d[i] = Complex.One;
            return new TransverseProfile(b, omegas, d, "test");
        }
        private static FaceSpec Face(double r, double kappa = 0) => new FaceSpec { RadiusXM = r, RadiusYM = r, ConicConstant = kappa };
        private static Func<double, double> N(double n) => _ => n;

        /// <summary>Phase of each point (sorted by radius) unwrapped outward from the axis, at stored frequency f.</summary>
        private static double[] Unwrapped(TransverseProfile p, int f, out double[] r)
        {
            var B = p.Basis; int nf = p.Omega.Length;
            var idx = Enumerable.Range(0, B.M).OrderBy(m => B.Radius[m]).ToArray();
            r = idx.Select(m => B.Radius[m]).ToArray();
            var ph = new double[idx.Length]; double prev = 0;
            for (int j = 0; j < idx.Length; j++)
            {
                double a = p.Data[idx[j] * nf + f].Phase;
                if (j > 0) a += 2 * Math.PI * Math.Round((prev - a) / (2 * Math.PI));
                ph[j] = prev = a;
            }
            return ph;
        }

        /// <summary>Least-squares coefficients of y = c0 + c1 r^2 + c2 r^4 + c3 r^6 over r &lt;= rmax.</summary>
        private static double[] FitEven(double[] r, double[] y, double rmax)
        {
            int k = 4; var ata = new double[k, k]; var aty = new double[k];
            for (int j = 0; j < r.Length; j++)
            {
                if (r[j] > rmax) continue;
                var row = new double[k]; double u = r[j] * r[j] / (rmax * rmax);
                for (int a = 0; a < k; a++) row[a] = Math.Pow(u, a);
                for (int a = 0; a < k; a++) { aty[a] += row[a] * y[j]; for (int b = 0; b < k; b++) ata[a, b] += row[a] * row[b]; }
            }
            // Gaussian elimination (4 x 4, well conditioned in the scaled variable u)
            for (int i = 0; i < k; i++)
                for (int j = i + 1; j < k; j++)
                {
                    double f = ata[j, i] / ata[i, i];
                    for (int c = i; c < k; c++) ata[j, c] -= f * ata[i, c];
                    aty[j] -= f * aty[i];
                }
            var x = new double[k];
            for (int i = k - 1; i >= 0; i--) { double s = aty[i]; for (int c = i + 1; c < k; c++) s -= ata[i, c] * x[c]; x[i] = s / ata[i, i]; }
            for (int a = 0; a < k; a++) x[a] /= Math.Pow(rmax, 2 * a);
            return x;
        }

        // ------------------------------------------------------------------------------------------ the screen itself

        [Test(Category = "transverse", Reference = "thin lens phase -k r^2 / (2 f) with f = n1 R / (n2 - n1) (paraxial refraction at a sphere, Born & Wolf 4.4): the sphere's sag R - sqrt(R^2 - r^2) differs from r^2 / (2R) by the factor 1 + r^2 / (4 R^2); the paraboloid (conic -1) sag is r^2 / (2R) at any radius", Tolerance = "1e-9 for r <= 6 um at R = 0.1 m (r^2 / 4R^2 = 9e-10); 1e-12 for the paraboloid out to 5 mm")]
        public void SphericalScreen_NearTheAxis_IsTheThinLensPhase()
        {
            double R = 0.1, n1 = 1.0, n2 = 1.5, w = W(Lam), f = n1 * R / (n2 - n1), k = n1 * w / C;
            foreach (var (extent, kappa, tol) in new[] { (6e-6, 0.0, 1e-9), (5e-3, -1.0, 1e-12) })
            {
                var b = new RadialBasis(64, extent);
                var p = Flat(b, w);
                FaceScreen.Apply(p, FaceScreen.Sag(b, Face(R, kappa), "test", out _), N(n1), N(n2), false, 1);
                for (int m = 0; m < b.M; m++)
                {
                    // the residual phase against the expected one (no unwrapping: the paraboloid's phase passes many 2 pi on this grid)
                    double expected = -k * b.Radius[m] * b.Radius[m] / (2 * f);
                    double residual = (p.Data[m] * Complex.FromPolarCoordinates(1, -expected)).Phase;
                    Assert.Less(Math.Abs(residual), tol * Math.Abs(expected) + 1e-15, "kappa " + kappa + ", r = " + b.Radius[m] + ": residual " + residual + " of " + expected);
                }
            }
        }

        [Test(Category = "transverse", Reference = "mirror sign: a paraboloid (conic -1) mirror of radius R in a medium n reflects with phase -2 (w/c) n r^2 / (2R) = -k r^2 / (2 f), f = R / 2 -- the thin quadratic phase the curved mirror applies (Optics/SurfaceOptics.cs, TransverseOps.ApplyLens); through the engine, a mirror with conicConstant -1 gives the same profile as the paraxial curved mirror. This pins the sign and the focal length of the reflective screen; it does not show that the paraboloid is free of aberration (the projected screen is exactly quadratic, so under the exact propagator it carries W040 = -r^4 / (8 f^3): docs/reference/components.md#curved-faces)", Tolerance = "1e-12 (screen against ApplyLens); 1e-10 (engine profiles)")]
        public void ReflectiveParaboloidScreen_HasTheMirrorSignAndFocalLengthRHalf()
        {
            // the sign and f = R / 2 of the reflective screen; the screen is a projection (exactly quadratic for kappa = -1), not the exact ray path
            double R = 0.4, w = W(Lam);
            var b = new RadialBasis(128, 3e-3);
            var g = Flat(b, w);
            for (int m = 0; m < b.M; m++) g.Data[m] = Math.Exp(-b.Radius[m] * b.Radius[m] / 1e-6);
            var air = MaterialLibrary.BuiltIn("Air");
            var screen = g.Clone();
            FaceScreen.Apply(screen, FaceScreen.Sag(b, R, -1, "test"), air.IndexAt, air.IndexAt, true, 1);
            var lens = TransverseOps.ApplyLens(g, _ => R / 2, air.IndexAt);
            for (int m = 0; m < b.M; m++)
            {
                Assert.Close(lens.Data[m].Real, screen.Data[m].Real, 1e-12, 1e-14, "Re at r = " + b.Radius[m]);
                Assert.Close(lens.Data[m].Imaginary, screen.Data[m].Imaginary, 1e-12, 1e-14, "Im at r = " + b.Radius[m]);
            }
            // through the engine: the conic mirror's screen against the paraxial curved mirror
            var spec = Spec(Gauss(Lam, 300e-15, 1e-9), O("inputBeam", O("kind", "gaussian", "w0M", 0.5e-3)));
            JsonObject Mirror(bool conic) => conic ? O("id", "m", "type", "mirror", "radiusOfCurvatureM", R, "conicConstant", -1.0) : O("id", "m", "type", "mirror", "radiusOfCurvatureM", R);
            var a = Go(SysM(Source(0.5e-3, 128, 3e-3), Mirror(true)), spec).Output.Profile;
            var c = Go(SysM(Source(0.5e-3, 128, 3e-3), Mirror(false)), spec).Output.Profile;
            double worst = 0, peak = c.Data.Max(z => z.Magnitude);
            for (int i = 0; i < c.Data.Length; i++) worst = Math.Max(worst, (a.Data[i] - c.Data[i]).Magnitude / peak);
            Assert.Less(worst, 1e-10, "conic -1 mirror profile = paraxial mirror profile");
            var sphere = Go(SysM(Source(0.5e-3, 128, 3e-3), O("id", "m", "type", "mirror", "radiusOfCurvatureM", R, "conicConstant", 0.0)), spec).Output.Profile;
            Assert.Greater(Enumerable.Range(0, c.Data.Length).Max(i => (sphere.Data[i] - c.Data[i]).Magnitude) / peak, 1e-9, "the sphere's exact sag differs (the reference can tell)");
        }

        // ------------------------------------------------------------------------------------------ spatial bulk with curved faces

        [Test(Category = "transverse", Reference = "Gaussian beam through two curved faces and the glass between them (ABCD of the tracked beam, Born & Wolf 4.4 / Kogelnik): the spatial element's profile (front screen, diffraction in the glass, back screen) has the tracked beam's 1/e^2 radius at the exit and after a gap; the same when the element starts from the tracked beam behind the front face (no carried profile, or one made stale by a 1-D gap: no second front focusing)", Tolerance = "1e-4 (reached: 1.1e-5; the profile's second-moment radius on a 256-point Hankel grid; sag r^4 terms below 1e-11 m over the beam)")]
        public void SpatialBulkWithCurvedFaces_FollowsTheTrackedBeam_WithoutDoubleFocusing()
        {
            double w0 = 0.5e-3;
            var spec = Spec(Gauss(Lam, 300e-15, 1e-9), O("inputBeam", O("kind", "gaussian", "w0M", w0)));
            JsonObject Bulk() => O("id", "b", "type", "bulk", "material", "glass", "lengthM", 0.01, "transverse", Radial(256, 3e-3),
                "faces", O("front", O("radiusOfCurvatureM", 0.1, "fresnel", false), "back", O("radiusOfCurvatureM", -0.2, "fresnel", false)));
            JsonObject Gap(string id, bool spatial) => spatial ? O("id", id, "type", "gap", "lengthM", 0.05, "material", "Vacuum", "transverse", Radial(256, 3e-3)) : O("id", id, "type", "gap", "lengthM", 0.02, "material", "Vacuum");
            var cases = new[] {
                ("carried exact profile", SysM(Source(w0, 256, 3e-3), Bulk(), Gap("g", true))),
                ("from the tracked beam (first spatial element)", SysM(Bulk(), Gap("g", true))),
                ("stale profile rescaled from the tracked beam", SysM(Source(w0, 256, 3e-3), Gap("g0", false), Bulk(), Gap("g", true))) };
            foreach (var (what, sys) in cases)
            {
                var r = Go(sys, spec);
                foreach (var id in new[] { "b", "g" })
                {
                    var rec = r.Records.First(x => x.Id == id);
                    double wp = r.At[id].Profile.SecondMomentRadius().Wx;
                    Assert.Close(rec.Values["trackedBeamRadiusXM"], wp, 1e-4, 0, what + ": radius after '" + id + "'");
                }
            }
            // the faces change the beam: the flat element gives another radius (the reference can tell)
            var flat = Go(SysM(Source(w0, 256, 3e-3), O("id", "b", "type", "bulk", "material", "glass", "lengthM", 0.01, "transverse", Radial(256, 3e-3)), Gap("g", true)), spec);
            var curved = Go(cases[0].Item2, spec);
            Assert.Greater(Math.Abs(flat.At["g"].Profile.SecondMomentRadius().Wx / curved.At["g"].Profile.SecondMomentRadius().Wx - 1), 0.02, "flat faces give another radius");
        }

        [Test(Category = "transverse", Reference = "flat faces: nothing changes on the grid (no screen, no thickness profile)", Tolerance = "bit-identical")]
        public void SpatialBulkWithFlatFaces_IsBitIdenticalToNoFaces()
        {
            var spec = Spec(Gauss(Lam, 300e-15, 2e-6), O("inputBeam", O("kind", "gaussian", "w0M", 0.3e-3)));
            JsonObject Bulk(bool faces)
            {
                var o = O("id", "b", "type", "bulk", "material", "kerrglass", "lengthM", 0.01, "selfSteepening", false, "raman", false, "transverse", Radial(64, 1.5e-3));
                if (faces) o.Set("faces", O("front", O("fresnel", false), "back", O("fresnel", false)));
                return o;
            }
            var a = Go(SysM(Source(0.3e-3, 64, 1.5e-3), Bulk(true)), spec).Output;
            var b = Go(SysM(Source(0.3e-3, 64, 1.5e-3), Bulk(false)), spec).Output;
            Assert.True(a.Ax.SequenceEqual(b.Ax), "spectrum bit-identical");
            Assert.True(a.Profile.Data.SequenceEqual(b.Profile.Data), "profile bit-identical");
        }

        // ------------------------------------------------------------------------------------------ thick lens

        [Test(Category = "transverse", Reference = "thick lens n = 1.5, R1 = +0.1 m, R2 = -0.1 m, d = 10 mm in vacuum: back focal length 0.098305 m (Hecht 6.1, the lensmaker equation with the thickness term); a collimated beam leaves the back vertex with the converging wavefront -k r^2 / (2 BFL) (near-axis r^2 coefficient of the profile phase, r^4 and r^6 fitted out)", Tolerance = "3e-4 (reached: 7.8e-5; Gaussian diffraction inside the glass over d = 10 mm at z_R(glass) = 4.6 m changes the exit curvature by ~1e-4)")]
        public void ThickLensOnTheProfile_ConvergesToTheBackFocalLength()
        {
            double w0 = 1e-3;
            var spec = Spec(Gauss(Lam, 300e-15, 1e-9), O("inputBeam", O("kind", "gaussian", "w0M", w0)));
            var lens = O("id", "l", "type", "lens", "material", "glass", "medium", "Vacuum", "thicknessM", 0.01,
                         "faces", O("front", O("radiusOfCurvatureM", 0.1, "fresnel", false), "back", O("radiusOfCurvatureM", -0.1, "fresnel", false)));
            var r = Go(SysM(Source(w0, 512, 4e-3), lens), spec);
            var p = r.At["l"].Profile;
            var ph = Unwrapped(p, p.MainSample, out var rr);
            var c = FitEven(rr, ph, 0.6e-3);
            double k = p.Omega[p.MainSample] / C, bfl = -k / (2 * c[1]);
            Assert.Close(0.098305084745762711, bfl, 3e-4, 0, "focus from the exit wavefront");
            Assert.Close(0.098305084745762711, r.Compiled.Elements[1].ReportedValues["lensBackFocalLengthM"], 1e-9, 0, "reported BFL");
            Assert.Greater(Math.Abs(bfl / 0.10169491525 - 1), 0.02, "the effective focal length (thin phase at f) is another number (the reference can tell)");
        }

        [Test(Category = "transverse", Reference = "pulse-front delay of a singlet, r^2 lambda (-dn/dlambda) / (2 c f (n - 1)) (Bor, Opt. Lett. 14, 119 (1989)): the two faces' screens give the phase delay +phi/w and the group delay +dphi/dw at r relative to the axis (engine convention: a later arrival is positive); group minus phase delay is -Bor's delay (at r the pulse front leads the phase front; the axis, behind the most glass, lags) (N-BK7, R1 = +0.1 m, R2 = -0.1 m, r = 0.25 mm at 1030 nm)", Tolerance = "1e-5 (reached: 1.5e-6, the sphere's sag against the paraboloid of Bor's formula, r^2 / 4R^2 = 1.6e-6; central difference in w over 1e-4 w0)")]
        public void SingletScreens_GiveBorsPulseFrontDelay()
        {
            var g = MaterialLibrary.BuiltIn("N-BK7");
            double w0 = W(Lam), dw = 1e-4 * w0, R1 = 0.1, R2 = -0.1;
            var b = new RadialBasis(64, 0.3e-3);
            int m = Enumerable.Range(0, b.M).OrderBy(i => Math.Abs(b.Radius[i] - 0.25e-3)).First();
            double r = b.Radius[m];
            var p = Flat(b, w0 - dw, w0, w0 + dw);
            FaceScreen.Apply(p, FaceScreen.Sag(b, Face(R1), "front", out _), N(1), g.IndexAt, false, 1);
            FaceScreen.Apply(p, FaceScreen.Sag(b, Face(R2), "back", out _), g.IndexAt, N(1), false, 1);
            // phase at r relative to the axis (below pi here, no unwrapping); the engine's convention (E = Re{A exp(-i w0 t)}, the field multiplied by
            // exp(i phi), +GDD puts red first): delay = +phi / w (phase), +dphi/dw (group); a later arrival is a positive delay
            double Phi(int f) => (p.Data[m * 3 + f] / p.Data[0 * 3 + f]).Phase;   // point 0 is the innermost (the radial basis is ordered by radius)
            double phaseDelay = Phi(1) / w0, groupDelay = (Phi(2) - Phi(0)) / (2 * dw);
            double lam = Lam, dl = 1e-4 * lam;
            double dndl = (g.IndexAt(2 * Math.PI * C / (lam + dl)) - g.IndexAt(2 * Math.PI * C / (lam - dl))) / (2 * dl);
            double fn1 = 1 / (1 / R1 - 1 / R2);   // f (n - 1) of the thin singlet
            // relative to the innermost Hankel point r0 (not quite the axis: r0^2 / r^2 = 2e-4 here)
            double r0 = b.Radius[0];
            double bor = FaceScreen.BorPulseFrontDelayS(r, lam, 2, dndl, fn1) - FaceScreen.BorPulseFrontDelayS(r0, lam, 2, dndl, fn1);
            double byHand = (r * r - r0 * r0) * lam * -dndl / (2 * C * fn1);
            Assert.Close(byHand, bor, 1e-14, 0, "FaceScreen.BorPulseFrontDelayS is Bor's formula");
            Assert.Greater(Math.Abs(Phi(1)), 0.3, "the lens phase at r is resolved");
            Assert.Greater(bor, 0, "Bor's delay is positive for a positive lens in normal dispersion");
            // the axis crosses the most glass and lags: at r the pulse front is ahead of the phase front by Bor's delay, relative to the axis
            Assert.Close(-bor, groupDelay - phaseDelay, 1e-5, 0, "at r the pulse front leads the phase front by Bor's delay (relative to the axis)");
        }

        [Test(Category = "transverse", Reference = "spherical aberration of a thin plano-convex screen (n = 1.5, R = 0.05 m, collimated light): the screen is the thin-element approximation, W040 = -(n - 1)(1 + (n - 1)^2) r^4 / (8 R^3) against the reference sphere of the paraxial focus, the same with the curved face first or last; the Seidel values (Born & Wolf 5.3, S_I = -A^2 h Delta(u / n) per surface) are (n - 1) r^4 / (8 R^3) times 1/n^2 + (n - 1)^2 (1 - 1/n^2) = 0.583 (curved face first) and n^2 = 2.25 (flat face first): the screen gives 2.14 and 0.556 of them (a limitation of the thin screen, docs/reference/components.md#curved-faces)", Tolerance = "1e-3 against the thin-element value (r^6 fitted out over r <= 1.5 mm)")]
        public void PlanoConvexScreen_SphericalAberration_IsTheThinElementValue()
        {
            double n = 1.5, R = 0.05, w = W(Lam), k = w / C, rmax = 1.5e-3;
            var b = new RadialBasis(512, rmax * 1.01);
            double f = R / (n - 1);
            double tea = -(n - 1) * (1 + (n - 1) * (n - 1)) / (8 * R * R * R);
            double seidelCurvedFirst = (n - 1) / (8 * R * R * R) * (1 / (n * n) + (n - 1) * (n - 1) * (1 - 1 / (n * n)));
            double seidelFlatFirst = (n - 1) / (8 * R * R * R) * n * n;
            foreach (bool curvedFirst in new[] { true, false })
            {
                var p = Flat(b, w);
                if (curvedFirst) FaceScreen.Apply(p, FaceScreen.Sag(b, Face(R), "front", out _), N(1), N(n), false, 1);
                else FaceScreen.Apply(p, FaceScreen.Sag(b, Face(-R), "back", out _), N(n), N(1), false, 1);
                var ph = Unwrapped(p, 0, out var rr);
                var opd = ph.Select(x => x / k).ToArray();                     // the field carries exp(i k OPD)
                var c = FitEven(rr, opd, rmax);
                Assert.Close(-1 / (2 * f), c[1], 1e-7, 0, "paraxial focus (curved " + (curvedFirst ? "first" : "last") + ")");
                double w040 = c[2] - 1 / (8 * f * f * f);                     // minus the reference sphere -(sqrt(f^2 + r^2) - f) = -r^2/2f + r^4/8f^3
                Assert.Close(tea, w040, 1e-3, 0, "W040 of the screen (curved " + (curvedFirst ? "first" : "last") + ")");
                Assert.Close(curvedFirst ? 2.142857 : 0.555556, Math.Abs(w040) / (curvedFirst ? seidelCurvedFirst : seidelFlatFirst), 1e-5, 0, "ratio to Seidel (documented limitation)");
            }
        }

        // ------------------------------------------------------------------------------------------ thickness profile for n2

        [Test(Category = "transverse", Reference = "thin piece: the Kerr phase at a point is k0 n2 I t(r), t = d - sag_front + sag_back; for a plano-convex plate (R = 0.05 m, d = 2 mm) the nonlinear rate of a flat-top field at each grid point, divided by the axis value, is t(r) / d = 1 - (R - sqrt(R^2 - r^2)) / d", Tolerance = "1e-9 (round-off of the Hankel transforms)")]
        public void PlanoConvexPlate_KerrRatePerPoint_IsTheThicknessRatio()
        {
            double R = 0.05, d = 2e-3;
            var grid = FrequencyGrid.Create(128, 10e-15, W(Lam));
            var basis = new RadialBasis(64, 3e-3);
            int n = grid.N;
            var t = FaceScreen.Thickness(FaceScreen.Sag(basis, Face(R), "front", out _), null, basis.M, d);
            var props = new Models.SpatialProperties { N2Scale = new Models.PointValuesField(t.Select(x => x / d).ToArray(), "t/d") };
            var med = new NonlinearMedium { N2 = 3e-20, EnableSelfSteepening = false, EnableRaman = false };
            var prob = new SpatialEnvelopeProblem(grid, basis, med, d, new double[n], Enumerable.Repeat(1.0, n).ToArray(), _ => 1.5, false, 0, 0, "t", props);
            double sig = 100e-15;
            var row = new Complex[n];
            for (int i = 0; i < n; i++) row[i] = 1e7 * Math.Exp(-grid.Time[i] * grid.Time[i] / (2 * sig * sig));
            var spec = SpectralTransform.TimeToFreq(row);
            var E = new Complex[basis.M * n];
            for (int m = 0; m < basis.M; m++) Array.Copy(spec, 0, E, m * n, n);
            basis.ToK(E, n);
            var rate = new Complex[E.Length];
            prob.Nonlinear(E, 0, rate);
            basis.ToSpace(rate, n);
            int ic = Array.IndexOf(spec.Select(z => z.Magnitude).ToArray(), spec.Max(z => z.Magnitude));
            int axis = Array.IndexOf(basis.Radius, basis.Radius.Min());   // the innermost Hankel point (r_0 = j_1 R / S, not 0)
            double T(double rr) => d - (R - Math.Sqrt(R * R - rr * rr));
            for (int m = 0; m < basis.M; m++)
            {
                double rr = basis.Radius[m], expected = T(rr) / T(basis.Radius[axis]);
                Assert.Close(expected, (rate[m * n + ic] / rate[axis * n + ic]).Real, 1e-9, 0, "t(r)/t(r0) at r = " + rr);
            }
        }

        [Test(Category = "transverse", Reference = "on the axis a plano-convex piece is d thick: the spatial element's B-integral (the largest k0 n2 t(r)/d I over the grid, integrated) equals the 1-D element's k0 n2 integral of I0 dz with the tracked beam behind the curved face (R = 2 m, d = 5 mm, w = 1 mm, 1 ps)", Tolerance = "5e-4 (reached: 6.8e-5; radial sampling of the peak intensity and the step control of the spatial stepper against the 1-D beam model)")]
        public void PlanoConvexKerrPiece_OnAxisB_EqualsTheOneDimensionalB()
        {
            var spec = Spec(Gauss(Lam, 1e-12, 2e-3), O("inputBeam", O("kind", "gaussian", "w0M", 1e-3), "physics", O("selfSteepening", false, "raman", false)));
            JsonObject Piece(bool spatial)
            {
                var o = O("id", "b", "type", "bulk", "material", "kerrglass", "lengthM", 5e-3, "faces", O("front", O("radiusOfCurvatureM", 2.0, "fresnel", false), "back", O("fresnel", false)));
                if (spatial) o.Set("transverse", Radial(128, 3.5e-3));
                return o;
            }
            double b1 = Go(SysM(Piece(false)), spec).Records[0].BIntegralRad;
            var rs = Go(SysM(Piece(true)), spec);
            double bs = rs.Records[0].BIntegralRad;
            Assert.Greater(b1, 0.3, "B is visible");
            Assert.Close(b1, bs, 5e-4, 0, "spatial vs 1-D B on the axis");
            Assert.True(rs.Records[0].Notes.Any(x => x.Contains("thickness t(x, y) / d")), "the n2 thickness scale is used");
        }
    }
}
