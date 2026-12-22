// CurvedFaceTests.cs -- curved end faces in the tracked Gaussian beam (Optics/FaceCurvature.cs, Engine/CompilerCoatedFace.cs TrackFace):
// the surface power of a refracting sphere (paraxial imaging equation), Coddington's tangential and sagittal powers on a tilted face
// (Kogelnik matrices written out here), cylindrical faces, and the errors for elements that take no curved face.
// Every expected value is computed here from the indices and the radii with plain ABCD matrices, never from the compiled faces.

using System;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Engine;
using UltrafastEngine.Materials;
using UltrafastEngine.Optics;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Curved end faces in the tracked beam: surface power, Coddington astigmatism, cylindrical faces, errors")]
    public class CurvedFaceTests
    {
        private const double Lam = 1030e-9;
        private static Material Air => MaterialLibrary.BuiltIn("Air");
        private static Material Fs => MaterialLibrary.BuiltIn("FusedSilica");

        private static SystemDescription Sys(params JsonObject[] elements)
        {
            var o = O("format", "ultrafast-system", "version", 2, "name", "curved faces");
            o.Set("elements", new JsonArray(elements));
            return SystemDescription.FromJson(o);
        }

        private static double Radius(Complex qHat) => Math.Sqrt(-Lam / (Math.PI * (1 / qHat).Imaginary));
        private static Complex Abcd(Complex q, double a, double b, double c, double d) => (a * q + b) / (c * q + d);

        [Test(Reference = "Paraxial refraction at a sphere, n2 / s2 - n1 / s1 = (n2 - n1) / R (Born & Wolf 4.4): reduced q^ = q / n obeys 1 / q^' = 1 / q^ - (n2 - n1) / R; flat back face keeps q^", Tolerance = "1e-12")]
        public void ConvexFrontFace_FocusesTheBeam_ByTheImagingEquation()
        {
            double w0b = 0.4e-3, L = 20e-3, R = 0.05, w0 = W(Lam), ng = Fs.IndexAt(w0), na = Air.IndexAt(w0);
            var spec = Spec(Gauss(Lam, 200e-15, 1e-9), O("inputBeam", O("kind", "gaussian", "w0M", w0b)));
            var q = new Complex(0, Math.PI * w0b * w0b * na / Lam) / na;
            q = 1 / (1 / q - (ng - na) / R);
            q += L / ng;
            double expected = Radius(q);
            var v = Go(Sys(O("id", "b", "type", "bulk", "material", "FusedSilica", "lengthM", L, "faces", O("front", O("radiusOfCurvatureM", R)))), spec).Records[0].Values;
            Assert.Close(expected, v["trackedBeamRadiusXM"], 1e-12, 0, "x radius after a convex front face");
            Assert.Close(expected, v["trackedBeamRadiusYM"], 1e-12, 0, "y radius (spherical: the same)");
            var flat = Go(Sys(O("id", "b", "type", "bulk", "material", "FusedSilica", "lengthM", L, "faces", "fresnel")), spec).Records[0].Values;
            Assert.Greater(Math.Abs(flat["trackedBeamRadiusXM"] / expected - 1), 1e-3, "the flat face gives another radius (the reference can tell)");
        }

        [Test(Reference = "Lensmaker power of two faces at zero thickness, P = (n - n_air)(1 / R1 - 1 / R2) (Born & Wolf 4.4): a thin lens in air of reduced matrix [[1, 0], [-P, 1]] (C = -n_air / f), then a gap of air (B = d / n_air); compared after the gap, where the focusing shows", Tolerance = "1e-12")]
        public void TwoCurvedFaces_AtZeroThickness_ActAsTheLensmakersThinLens()
        {
            double w0b = 0.4e-3, R1 = 0.2, R2 = -0.25, gap = 0.15, w0 = W(Lam), ng = Fs.IndexAt(w0), na = Air.IndexAt(w0);
            var spec = Spec(Gauss(Lam, 200e-15, 1e-9), O("inputBeam", O("kind", "gaussian", "w0M", w0b)));
            var q = new Complex(0, Math.PI * w0b * w0b / Lam);                     // reduced q^ = q / n of the input waist (n q^ = i pi w0^2 n / lambda)
            double p = (ng - na) * (1 / R1 - 1 / R2);
            q = Abcd(q, 1, 0, -p, 1); q += gap / na;
            var faces = O("front", O("radiusOfCurvatureM", R1), "back", O("radiusOfCurvatureM", R2));
            var r = Go(Sys(O("id", "b", "type", "bulk", "material", "FusedSilica", "lengthM", 0.0, "faces", faces), O("id", "g", "type", "gap", "lengthM", gap)), spec);
            Assert.Close(Radius(q), r.Records[1].Values["trackedBeamRadiusXM"], 1e-12, 0, "radius after the gap (x)");
            Assert.Close(Radius(q), r.Records[1].Values["trackedBeamRadiusYM"], 1e-12, 0, "radius after the gap (y)");
            var noLens = Radius(new Complex(0, Math.PI * w0b * w0b / Lam) + gap / na);
            Assert.Greater(Math.Abs(noLens / Radius(q) - 1), 1e-2, "the faces change the radius after the gap (the reference can tell)");
        }

        [Test(Reference = "Coddington / Kogelnik ABCD matrices of a tilted spherical surface: tangential [[cos t2 / cos t1, 0], [-Delta / (R cos t1 cos t2), cos t1 / cos t2]], sagittal [[1, 0], [-Delta / R, 1]], Delta = n2 cos t2 - n1 cos t1", Tolerance = "1e-12")]
        public void TiltedCurvedFrontFace_HasCoddingtonTangentialAndSagittalPower()
        {
            double w0b = 0.4e-3, L = 15e-3, R = 0.1, tilt = 35 * Math.PI / 180, w0 = W(Lam), ng = Fs.IndexAt(w0), na = Air.IndexAt(w0);
            var spec = Spec(Gauss(Lam, 200e-15, 1e-9), O("inputBeam", O("kind", "gaussian", "w0M", w0b)));
            double t1 = tilt, t2 = Math.Asin(na * Math.Sin(t1) / ng), c1 = Math.Cos(t1), c2 = Math.Cos(t2), delta = ng * c2 - na * c1;
            var q0 = new Complex(0, Math.PI * w0b * w0b / Lam);
            // front face, then L / n_g of reduced path (both parallel faces: the back face is flat with the reverse magnification)
            var qx = Abcd(q0, c2 / c1, 0, -delta / (R * c1 * c2), c1 / c2); qx += L / ng; qx = Abcd(qx, c1 / c2, 0, 0, c2 / c1);
            var qy = Abcd(q0, 1, 0, -delta / R, 1); qy += L / ng;
            var el = O("id", "b", "type", "bulk", "material", "FusedSilica", "lengthM", L, "faces", O("front", O("tiltDeg", 35, "radiusOfCurvatureM", R), "back", O("tiltDeg", 35)));
            var v = Go(Sys(el), spec).Records[0].Values;
            Assert.Close(Radius(qx), v["trackedBeamRadiusXM"], 1e-12, 0, "tangential radius");
            Assert.Close(Radius(qy), v["trackedBeamRadiusYM"], 1e-12, 0, "sagittal radius");
            Assert.Greater(Math.Abs(Radius(qx) / Radius(qy) - 1), 1e-3, "astigmatic (the reference can tell)");
        }

        [Test(Reference = "A cylindrical face has power in one plane only: radiusOfCurvatureXM gives the x plane the sphere's imaging equation and leaves y free", Tolerance = "1e-12")]
        public void CylindricalFace_FocusesOnlyOnePlane()
        {
            double w0b = 0.4e-3, L = 10e-3, R = 0.08, w0 = W(Lam), ng = Fs.IndexAt(w0);
            var spec = Spec(Gauss(Lam, 200e-15, 1e-9), O("inputBeam", O("kind", "gaussian", "w0M", w0b)));
            var q0 = new Complex(0, Math.PI * w0b * w0b / Lam);
            var qx = 1 / (1 / q0 - (ng - Air.IndexAt(w0)) / R) + L / ng; var qy = q0 + L / ng;
            var v = Go(Sys(O("id", "b", "type", "bulk", "material", "FusedSilica", "lengthM", L, "faces", O("front", O("radiusOfCurvatureXM", R)))), spec).Records[0].Values;
            Assert.Close(Radius(qx), v["trackedBeamRadiusXM"], 1e-12, 0, "x");
            Assert.Close(Radius(qy), v["trackedBeamRadiusYM"], 1e-12, 0, "y");
        }

        [Test(Reference = "input validation", Tolerance = "message")]
        public void CurvedFaces_OnPlatesPrismsAmplifiersAndZeroRadius_AreErrors()
        {
            string Err(JsonObject el)
            {
                try { Compiler.Compile(Sys(el), Spec(Gauss(Lam, 100e-15, 1e-9))); return null; }
                catch (Exception ex) { return ex.Message; }
            }
            var radius = O("front", O("radiusOfCurvatureM", 0.1));
            var m = Err(O("id", "p", "type", "plate", "material", "FusedSilica", "thicknessM", 1e-3, "faces", radius));
            Assert.True(m != null && m.Contains("plate"), "plate: " + m);
            m = Err(O("id", "b", "type", "bulk", "material", "FusedSilica", "lengthM", 1e-3, "faces", O("front", O("radiusOfCurvatureM", 0))));
            Assert.True(m != null && m.Contains("non-zero"), "zero radius: " + m);
        }

        // ------------------------------------------------------------------------------------------ thick lens

        private static JsonObject Lens(double r1, double r2, double d, string material = "N-BK7") =>
            O("id", "l", "type", "lens", "material", material, "thicknessM", d, "faces", O("front", O("radiusOfCurvatureM", r1), "back", O("radiusOfCurvatureM", r2)));

        [Test(Reference = "Lensmaker equation with the thickness term (Hecht, Optics 6.1): P = (n - 1)(1 / R1 - 1 / R2) + (n - 1)^2 d / (n R1 R2); cardinal points f, BFL = f (1 - P1 d / n), principal plane f P1 d / n inside the back vertex", Tolerance = "1e-12")]
        public void ThickLens_CardinalPoints_FollowTheLensmakerEquation()
        {
            // the numbers of the design (n = 1.5, R1 = +0.1 m, R2 = -0.1 m, d = 10 mm): 1 / f = 9.8333 / m, f = 0.101695 m, BFL = 0.098305 m, H' = 3.3898 mm
            var t = Optics.FaceCurvature.ThickLens(1.5, 1.0, 0.1, -0.1, 0.01);
            Assert.Close(1 / 9.8333333333333333, t.EffectiveFocalLengthM, 1e-12, 0, "f");
            Assert.Close(0.098305084745762711, t.BackFocalLengthM, 1e-12, 0, "BFL");
            Assert.Close(0.0033898305084745763, t.BackPrincipalPlaneM, 1e-12, 0, "H' inside the back vertex");
            Assert.Close(t.BackFocalLengthM, t.FrontFocalLengthM, 1e-12, 0, "symmetric lens: FFL = BFL");
            // the same numbers through the compiled element
            double w0 = W(Lam), n = MaterialLibrary.BuiltIn("N-BK7").IndexAt(w0), na = Air.IndexAt(w0);
            var ce = Compiler.Compile(Sys(Lens(0.1, -0.1, 0.01)), Spec(Gauss(Lam, 100e-15, 1e-9))).Elements[0];
            double p1 = (n - na) / 0.1, p2 = (na - n) / -0.1, p = p1 + p2 - p1 * p2 * 0.01 / n;
            Assert.Close(na / p, ce.ReportedValues["lensEffectiveFocalLengthM"], 1e-12, 0, "compiled f");
            Assert.Close(na / p * (1 - p1 * 0.01 / n), ce.ReportedValues["lensBackFocalLengthM"], 1e-12, 0, "compiled BFL");
        }

        [Test(Reference = "Thick lens focus from plain ABCD: the waist behind a collimated Gaussian beam through the lens (Self, Appl. Opt. 22, 658 (1983)) is at f' = BFL for a beam far smaller than the Rayleigh range of the focus", Tolerance = "1e-9")]
        public void ThickLens_FocusesACollimatedBeam_AtTheBackFocalDistance()
        {
            double w0b = 5e-3, R = 0.1, d = 0.01, w0 = W(Lam), n = MaterialLibrary.BuiltIn("N-BK7").IndexAt(w0), na = Air.IndexAt(w0);
            // an element after the lens tells where the beam is smallest: a gap of the back focal length
            var t = Optics.FaceCurvature.ThickLens(n, na, R, -R, d);
            var spec = Spec(Gauss(Lam, 200e-15, 1e-9), O("inputBeam", O("kind", "gaussian", "w0M", w0b)));
            double wAt(double gap)
            {
                var sys = Sys(Lens(R, -R, d), O("id", "g", "type", "gap", "lengthM", gap));
                return Go(sys, spec).Records[1].Values["trackedBeamRadiusXM"];
            }
            // a Gaussian beam of waist w0b at the lens focuses at the distance found by the exact q transform: reference by matrices
            Complex q = new Complex(0, Math.PI * w0b * w0b / Lam);
            double p1 = (n - na) / R, p2 = (na - n) / -R;
            q = 1 / (1 / q - p1); q += d / n; q = 1 / (1 / q - p2);
            double zFocus = -q.Real * na;                       // distance from the back vertex to the waist
            Assert.Close(zFocus, t.BackFocalLengthM, 1e-5, 0, "waist at the back focal point (the Gaussian focal shift is (f / z_R)^2 = 2e-6 here)");
            Assert.Close(Radius(q + zFocus / na), wAt(zFocus), 1e-9, 0, "radius at the waist from the compiled lens");
        }

        [Test(Reference = "Zero-thickness limit: the thick lens equals the thin lens of the lensmaker focal length f = n_air / P, reduced C = -n_air / f; compared after a gap of air (B = d / n_air)", Tolerance = "1e-12")]
        public void ThickLens_AtZeroThickness_EqualsTheThinLens()
        {
            double w0b = 0.4e-3, gap = 0.12, w0 = W(Lam), n = MaterialLibrary.BuiltIn("N-BK7").IndexAt(w0), na = Air.IndexAt(w0);
            double p = (n - na) * (1 / 0.2 + 1 / 0.3), f = na / p;
            var spec = Spec(Gauss(Lam, 200e-15, 1e-9), O("inputBeam", O("kind", "gaussian", "w0M", w0b)));
            var g = O("id", "g", "type", "gap", "lengthM", gap);
            var thick = Go(Sys(O("id", "l", "type", "lens", "material", "N-BK7", "faces", O("front", O("radiusOfCurvatureM", 0.2), "back", O("radiusOfCurvatureM", -0.3))), g), spec).Records[1].Values;
            var thin = Go(Sys(O("id", "l", "type", "lens", "focalLengthM", f), O("id", "g", "type", "gap", "lengthM", gap)), spec).Records[1].Values;
            var q = Abcd(new Complex(0, Math.PI * w0b * w0b / Lam), 1, 0, -na / f, 1) + gap / na;
            Assert.Close(Radius(q), thin["trackedBeamRadiusXM"], 1e-12, 0, "thin lens element against the hand matrix");
            Assert.Close(Radius(q), thick["trackedBeamRadiusXM"], 1e-12, 0, "thick lens at zero thickness against the hand matrix");
            Assert.Greater(Math.Abs(Radius(new Complex(0, Math.PI * w0b * w0b / Lam) + gap / na) / Radius(q) - 1), 1e-2, "the lens changes the radius after the gap (the reference can tell)");
        }

        [Test(Reference = "input validation", Tolerance = "message")]
        public void ThickLens_FocalLengthThatDisagreesWithTheRadii_IsAnErrorNamingBoth()
        {
            var el = Lens(0.1, -0.1, 0.01); el.Set("focalLengthM", 0.2);
            string m = null;
            try { Compiler.Compile(Sys(el), Spec(Gauss(Lam, 100e-15, 1e-9))); } catch (Exception ex) { m = ex.Message; }
            Assert.True(m != null && m.Contains("focalLengthM") && m.Contains("effective focal length"), "message: " + m);
            var noMat = O("id", "l", "type", "lens", "faces", O("front", O("radiusOfCurvatureM", 0.1)));
            m = null;
            try { Compiler.Compile(Sys(noMat), Spec(Gauss(Lam, 100e-15, 1e-9))); } catch (Exception ex) { m = ex.Message; }
            Assert.True(m != null && m.Contains("material"), "needs material: " + m);
        }

        // ------------------------------------------------------------------------------------------ the beam inside the element

        private const double N2 = 1e-23;

        /// <summary>k0 n2 I0 L_eff of a Gaussian beam inside a medium of index n: the beam (reduced q^ just behind the front face) has its waist
        /// zw behind the vertex and Rayleigh range zR = Im(n q^); I0 = 2 P / (pi w0^2), w0^2 = zR lambda / (pi n).</summary>
        private static double AnalyticBInside(Complex qHatInside, double n, double length, double power)
        {
            var q = n * qHatInside; double zw = -q.Real, zr = q.Imaginary, w0sq = zr * Lam / (Math.PI * n);
            return 2 * Math.PI / Lam * N2 * 2 * power / (Math.PI * w0sq) * zr * (Math.Atan((length - zw) / zr) + Math.Atan(zw / zr));
        }

        private static SystemDescription FlatSys(double n, JsonObject element)
        {
            var o = O("format", "ultrafast-system", "version", 2, "name", "inside", "materials", O("flat", FlatMaterial(N2, n)));
            o.Set("elements", new JsonArray(new[] { element }));
            return SystemDescription.FromJson(o);
        }

        [Test(Reference = "Gaussian beam B = 4 pi n n2 P [atan(z2 / zR) - atan(z1 / zR)] / lambda^2 (k0 n2 I0 L_eff, Siegman ch. 17) for the beam behind a curved front face", Tolerance = "1e-3")]
        public void BulkBehindACurvedFace_UsesTheBeamInsideTheElement_ForItsBIntegral()
        {
            double w0b = 0.5e-3, L = 30e-3, R = 0.06, n = 1.5, energy = 100e-6, tau = 200e-15;
            double peak = energy * Math.Log(1 + Math.Sqrt(2)) / tau;
            var spec = Spec(O("shape", "sech2", "centerWavelengthM", Lam, "durationFwhmS", tau, "energyJ", energy), O("inputBeam", O("kind", "gaussian", "w0M", w0b), "physics", O("selfSteepening", false)));
            var el = O("id", "b", "type", "bulk", "material", "flat", "lengthM", L, "faces", O("front", O("radiusOfCurvatureM", R, "fresnel", false), "back", O("fresnel", false)));
            double na = Air.IndexAt(W(Lam));
            var q = new Complex(0, Math.PI * w0b * w0b / Lam);
            var qIn = 1 / (1 / q - (n - na) / R);
            double expected = AnalyticBInside(qIn, n, L, peak);
            double b = Go(FlatSys(n, el), spec).Records[0].BIntegralRad;
            Assert.Close(expected, b, 1e-3, 0, "B behind the curved face");
            var flatFace = O("id", "b", "type", "bulk", "material", "flat", "lengthM", L, "faces", O("front", O("fresnel", false), "back", O("fresnel", false)));
            double bFlat = Go(FlatSys(n, flatFace), spec).Records[0].BIntegralRad;
            Assert.Greater(Math.Abs(bFlat / expected - 1), 0.05, "the entrance beam would give another B (the reference can tell)");
        }

        [Test(Reference = "Snell's law and the tilted-interface magnification cos(theta2) / cos(theta1) of the tangential beam radius (Kogelnik et al. 1972): B behind a tilted flat front face", Tolerance = "1e-3")]
        public void BulkBehindATiltedFace_UsesTheMagnifiedBeam_ForItsBIntegral()
        {
            double w0b = 0.5e-3, L = 20e-3, n = 1.5, energy = 100e-6, tau = 200e-15, tilt = 55 * Math.PI / 180;
            double peak = energy * Math.Log(1 + Math.Sqrt(2)) / tau, na = Air.IndexAt(W(Lam));
            var spec = Spec(O("shape", "sech2", "centerWavelengthM", Lam, "durationFwhmS", tau, "energyJ", energy), O("inputBeam", O("kind", "gaussian", "w0M", w0b), "physics", O("selfSteepening", false)));
            var el = O("id", "b", "type", "bulk", "material", "flat", "lengthM", L, "faces", O("front", O("tiltDeg", 55, "fresnel", false), "back", O("tiltDeg", 55, "fresnel", false)));
            double t2 = Math.Asin(na * Math.Sin(tilt) / n), a = Math.Cos(t2) / Math.Cos(tilt);
            var q = new Complex(0, Math.PI * w0b * w0b / Lam);
            // the beam inside: x magnified by a, y unchanged: an elliptical beam of area ~ a w^2; B uses the on-axis intensity 2P / (pi wx wy)
            var qx = a * a * q;   // diag(a, 1/a) on a waist: q' = a^2 q
            // the two axes: intensity ~ 1 / (wx wy); for the product of the two Gaussian factors the integral is not the sum of the two single-axis ones, so integrate numerically
            double zrx = (n * qx).Imaginary, zry = (n * q).Imaginary, zwx = -(n * qx).Real, zwy = -(n * q).Real;
            double sum = 0; int N = 20000;
            for (int k = 0; k < N; k++)
            {
                double z = (k + 0.5) * L / N;
                double wx2 = zrx * Lam / (Math.PI * n) * (1 + Math.Pow((z - zwx) / zrx, 2)), wy2 = zry * Lam / (Math.PI * n) * (1 + Math.Pow((z - zwy) / zry, 2));
                sum += 2 * peak / (Math.PI * Math.Sqrt(wx2 * wy2)) * L / N;
            }
            double expected = 2 * Math.PI / Lam * N2 * sum;
            double b = Go(FlatSys(n, el), spec).Records[0].BIntegralRad;
            Assert.Close(expected, b, 1e-3, 0, "B behind the tilted face");
        }
            // ------------------------------------------------------------------------------------------ crystal and gain behind the front face

        [Test(Reference = "Paraxial refraction at a sphere (Born & Wolf 4.4): the crystal's beam model starts behind the curved front face, reduced 1 / q^' = 1 / q^ - (n - n_air) / R, then q^(z) = q^' + z / n", Tolerance = "1e-12")]
        public void CrystalBehindACurvedFace_GetsTheFocusedBeam()
        {
            double w0b = 0.5e-3, L = 4e-3, R = 0.03, w0 = W(Lam), na = Air.IndexAt(w0);
            var bbo = Crystals.CrystalLibrary.Get("BBO", double.NaN);
            var o = new double[1]; bbo.Nx.Evaluate(new[] { w0 }, o); double n = o[0];
            var spec = Spec(Gauss(Lam, 200e-15, 1e-9), O("inputBeam", O("kind", "gaussian", "w0M", w0b)));
            var el = O("id", "x", "type", "crystal", "crystal", "BBO", "lengthM", L, "cut", O("thetaDeg", 23.4, "phiDeg", 0), "interaction", O("process", "shg", "type", "I"),
                       "faces", O("front", O("radiusOfCurvatureM", R), "back", "fresnel"));
            var ce = Compiler.Compile(Sys(el), spec).Elements[0];
            var beam = ((Crystals.CrystalElement)ce.Active).Beam;
            var q = Abcd(new Complex(0, Math.PI * w0b * w0b / Lam), 1, 0, -(n - na) / R, 1);
            foreach (double z in new[] { 0.0, L / 2, L })
            {
                double expected = Radius(q + z / n);
                Assert.Close(expected, beam.RadiusX(z), 1e-12, 0, "crystal beam radius x at z = " + z);
                Assert.Close(expected, beam.RadiusY(z), 1e-12, 0, "crystal beam radius y at z = " + z);
            }
            Assert.Greater(Math.Abs(beam.RadiusX(L) / w0b - 1), 1e-2, "the entrance beam would give another radius (the reference can tell)");
        }

        [Test(Reference = "Tilted-interface magnification cos(theta2) / cos(theta1) of the tangential radius (Kogelnik et al., IEEE JQE 8, 373 (1972)): the gain element's signal mode radius sqrt(wx wy) behind a tilted front face is sqrt(a) w, so its SPM B-integral (k0 n2 / A int P dz, A = pi w^2 / 2) falls by 1 / a against the same medium at normal incidence -- with unit gain (P constant) and with inversion 0 (reabsorption, P decaying as exp(-alpha z): the exponential-mean B is linear in P0 / A whatever the SPM sub-step count)", Tolerance = "1e-5 (a 1 ps pulse: the dispersion acting on the SPM chirp, which lowers the peak power in proportion to B and so differs between the two B values, stays below 3e-6; before S2.7 the rectangle rule moved the absorbing ratio by 1.2 %)")]
        public void GainBehindATiltedFace_UsesTheMagnifiedModeArea()
        {
            double w0b = 0.5e-3, L = 2e-3, tilt = 55 * Math.PI / 180, w0 = W(Lam), na = Air.IndexAt(w0), n = MaterialLibrary.BuiltIn("YAG").IndexAt(w0);
            double t2 = Math.Asin(na * Math.Sin(tilt) / n), a = Math.Cos(t2) / Math.Cos(tilt);
            // B ~ 0.06 normal (2 SPM sub-steps) and ~ 0.04 tilted (1 sub-step): the ratio also checks that B does not depend on the sub-step count
            var spec = Spec(Gauss(Lam, 1e-12, 33e-6), O("inputBeam", O("kind", "gaussian", "w0M", w0b)));
            JsonObject G(JsonObject inversion, JsonObject faces) => O("id", "g", "type", "gain", "medium", "Yb:YAG", "lengthM", L, "inversion", inversion, "faces", faces);
            ElementRecord Run(JsonObject inversion, bool tilted) => Go(Sys(G(inversion, tilted
                ? O("front", O("tiltDeg", 55, "fresnel", false), "back", O("tiltDeg", 55, "fresnel", false))
                : O("front", O("fresnel", false), "back", O("fresnel", false)))), spec).Records[0];
            // unit small-signal gain: P constant along the medium
            var flat = Run(O("smallSignalGain", 1.0), false); var tilted = Run(O("smallSignalGain", 1.0), true);
            Assert.Greater(flat.BIntegralRad, 1e-2, "SPM is visible");
            Assert.Close(1 / a, tilted.BIntegralRad / flat.BIntegralRad, 1e-5, 0, "unit gain: B ratio = 1 / magnification (a = " + a.ToString("G5") + ")");
            // inversion 0: Yb:YAG reabsorbs at 1030 nm, the power decays along the medium; the tilted face lowers B (fewer SPM sub-steps)
            var flat0 = Run(O("fraction", 0.0), false); var tilted0 = Run(O("fraction", 0.0), true);
            Assert.Less(flat0.BIntegralRad, 0.99 * flat.BIntegralRad, "inversion 0 absorbs (B below the unit-gain value)");
            Assert.Close(1 / a, tilted0.BIntegralRad / flat0.BIntegralRad, 1e-5, 0, "inversion 0: B ratio = 1 / magnification");
        }

        [Test(Reference = "Behaviour: a 1-D bulk element's curved faces leave a carried profile to be rescaled from the tracked beam, which includes them (a note, no warning); a spatial bulk element takes them as sag screens; a lens with radii applies its faces' sag screens to the profile; flat faces say nothing")]
        public void CurvedFaces_BeforeASpatialGrid_AreNotedNotWarned()
        {
            var spec = Spec(Gauss(Lam, 300e-15, 1e-9), O("inputBeam", O("kind", "gaussian", "w0M", 0.5e-3)));
            JsonObject Gap() => O("id", "g", "type", "gap", "lengthM", 0.05, "transverse", O("model", "radial", "points", 64, "radiusM", 2e-3));
            bool Warns(JsonObject el) => Compiler.Compile(Sys(el, Gap()), spec).Warnings.Any(w => w.Contains("curved faces focus the tracked Gaussian beam only"));
            var bulk = O("id", "b", "type", "bulk", "material", "FusedSilica", "lengthM", 5e-3, "faces", O("front", O("radiusOfCurvatureM", 0.1)));
            Assert.True(!Warns(bulk), "1-D bulk with a curved face before a spatial grid: no warning");
            Assert.True(Compiler.Compile(Sys(bulk, Gap()), spec).Elements[0].Notes.Any(nt => nt.Contains("rescaled at the next spatial element from the tracked beam, which includes the curved faces")), "the bulk note says how the profile is rescaled");
            Assert.True(!Warns(O("id", "b", "type", "bulk", "material", "FusedSilica", "lengthM", 5e-3)), "flat bulk: no warning");
            var lens = O("id", "l", "type", "lens", "material", "N-BK7", "thicknessM", 3e-3, "faces", O("front", O("radiusOfCurvatureM", 0.2), "back", O("radiusOfCurvatureM", -0.3)));
            Assert.True(!Warns(lens), "lens with radii before a spatial grid: no warning (it focuses the profile)");
            Assert.True(Compiler.Compile(Sys(lens, Gap()), spec).Elements[0].Notes.Any(nt => nt.Contains("the lens focuses the profile")), "the lens note says the profile is focused");
        }

        // ------------------------------------------------------------------------------------------ nonlinear back-face coating

        [Test(Reference = "B of a face coating = k0 n2 Leff P / A, A = pi w^2 / 2 (Level 1): the back face sees the beam at the back vertex, from hand ABCD (curved front face 1 / q^' = 1 / q^ - (n - n_air) / R, then L / n); the front-flat element of the same coating gives k0 n2 Leff with the entrance area", Tolerance = "1e-12")]
        public void BackFaceCoating_BehindACurvedFrontFace_UsesTheBeamAtTheBackVertex()
        {
            double w0b = 0.5e-3, L = 20e-3, R = 0.05, w0 = W(Lam), na = Air.IndexAt(w0), n = Fs.IndexAt(w0);
            var spec = Spec(Gauss(Lam, 200e-15, 1e-9), O("inputBeam", O("kind", "gaussian", "w0M", w0b)));
            JsonObject Coat() => O("coating", O("kind", "stack", "layers", A(O("n", 1.38, "thicknessM", 187e-9)), "nonlinear", O("n2M2PerW", 1e-19)));
            CoatingFaceSegment Seg(JsonObject front)
            {
                var ce = Compiler.Compile(Sys(O("id", "b", "type", "bulk", "material", "FusedSilica", "lengthM", L, "faces", O("front", front, "back", Coat()))), spec).Elements[0];
                return ce.FaceSegments.Single().Segment;
            }
            var curved = Seg(O("radiusOfCurvatureM", R, "fresnel", false));
            var flat = Seg(O("fresnel", false));
            var q = Abcd(new Complex(0, Math.PI * w0b * w0b / Lam), 1, 0, -(n - na) / R, 1) + L / n;
            double wb = Radius(q), areaBack = Math.PI * wb * wb / 2, areaIn = Math.PI * w0b * w0b / 2;
            Assert.Close(areaBack, curved.S.Area(null).Item1, 1e-12, 0, "area of the back-face coating = the beam at the back vertex");
            Assert.Close(areaIn, flat.S.Area(null).Item1, 1e-12, 0, "flat front face, normal incidence: the entrance beam (unchanged)");
            Assert.Close(flat.BPerWAtCarrier * areaIn / areaBack, curved.BPerWAtCarrier, 1e-12, 0, "B per watt = k0 n2 Leff / A at the back vertex");
            Assert.Greater(Math.Abs(areaBack / areaIn - 1), 0.05, "the entrance beam would give another area (the reference can tell)");
        }

        // ------------------------------------------------------------------------------------------ Kerr-lensed beam leaving through a curved back face

        private static Results.RunResult KerrRun(double energyJ, double rBack)
        {
            var o = O("format", "ultrafast-system", "version", 2, "name", "kerr curved", "materials", O("flat", FlatMaterial(0, 1.45)));
            o.Set("elements", new JsonArray(new[] {
                O("id", "b", "type", "bulk", "material", "flat", "lengthM", 0.04, "n2", 2.7e-20, "selfSteepening", false, "raman", false, "kerrLens", "peak",
                  "faces", O("front", O("fresnel", false), "back", O("radiusOfCurvatureM", rBack, "fresnel", false))),
                O("id", "g", "type", "gap", "lengthM", 0.1) }));
            return Go(SystemDescription.FromJson(o), Spec(Gauss(Lam, 300e-15, energyJ), O("inputBeam", O("kind", "gaussian", "w0M", 100e-6), "physics", O("beamTracking", "on"))));
        }

        [Test(Reference = "The Kerr-lensed exit beam inside (q^ from the lensed radius, slope and Lambda: 1 / q^ = n w'/w - i n Lambda / w^2) leaves through the curved back face by its paraxial matrix 1 / q^' = 1 / q^ - (n_air - n) / R2; P -> 0: the carried beam is the tracked one", Tolerance = "1e-7 (P -> 0, RK4 against ABCD); 1e-10 (the back face's matrix on the lensed exit)")]
        public void CarriedKerrBeam_LeavesThroughTheCurvedBackFace()
        {
            const double R2 = -0.03, n = 1.45;
            double na = Air.IndexAt(W(Lam));
            // P -> 0: the carried beam equals the compile-time tracked beam on the bulk and on the gap after it
            var low = KerrRun(1e-16, R2);
            Assert.True(low.CarriedBeams.ContainsKey("b"), "a beam is carried");
            foreach (var rec in low.Records)
            {
                var compiled = low.Compiled.Elements.First(e => e.Id == rec.Id).BeamOut;
                Assert.Close(compiled.RadiusX, rec.Values["trackedBeamRadiusXM"], 1e-7, 0, rec.Id + ": radius");
                Assert.Close(1 / compiled.CurvatureX, 1 / rec.Values["trackedCurvatureXM"], 1e-7, 1e-9, rec.Id + ": curvature");
            }
            // at a third of the critical power: the lensed exit q inside, then the back face's matrix
            var r = KerrRun(1.5e-6, R2);
            var ce = r.Compiled.Elements[0];
            double p = r.Records[0].Values["kerrLensPowerW"];
            Physics.KerrLens.Integrate(ce.BeamIn.ToModel(n), 2.7e-20, n, p, 0.04, Physics.KerrLens.LensFactor("secondMoment"), out double collapse, out Physics.KerrLensExit exit);
            Assert.True(double.IsNaN(collapse), "no collapse");
            var qIn = 1 / new Complex(n * exit.SlopeX / exit.RadiusXM, -n * exit.LambdaXM / (exit.RadiusXM * exit.RadiusXM));
            var qOut = Abcd(qIn, 1, 0, -(na - n) / R2, 1);
            var carried = r.CarriedBeams["b"];
            Assert.Close(qOut.Real, carried.Qx.Real, 1e-10, 1e-15, "Re q^ after the back face");
            Assert.Close(qOut.Imaginary, carried.Qx.Imaginary, 1e-10, 0, "Im q^ after the back face");
            Assert.Greater(Math.Abs((1 / qIn).Real - (1 / qOut).Real) * Math.Abs(R2), 0.1, "the back face changes the curvature (the reference can tell)");
        }

        // ------------------------------------------------------------------------------------------ what the curved faces do not do (warnings)

        [Test(Reference = "input validation: tilted curved faces on a spatial grid act on the tracked beam only (warned about); untilted ones are sag screens (no warning); total internal reflection at a curved face is warned about, not given a sagittal-only power", Tolerance = "message")]
        public void CurvedFaces_TiltedOnASpatialGrid_OrBeyondTheCriticalAngle_AreWarnings()
        {
            var spec = Spec(Gauss(Lam, 200e-15, 1e-9), O("inputBeam", O("kind", "gaussian", "w0M", 0.5e-3)));
            var spatial = O("id", "b", "type", "bulk", "material", "FusedSilica", "lengthM", 5e-3, "transverse", O("model", "radial", "points", 64),
                            "faces", O("front", O("radiusOfCurvatureM", 0.1)));
            var cs = Compiler.Compile(Sys(spatial), spec);
            Assert.True(!cs.Warnings.Any(w => w.Contains("tracked Gaussian beam only")), "untilted curved faces on a spatial bulk element: no warning: " + string.Join(" | ", cs.Warnings));
            Assert.True(cs.Elements[0].Notes.Any(nt => nt.Contains("sag phase screens")), "the note says the faces are sag screens");
            var tilted = O("id", "b", "type", "bulk", "material", "FusedSilica", "lengthM", 5e-3, "transverse", O("model", "radial", "points", 64),
                            "faces", O("front", O("tiltDeg", 10, "radiusOfCurvatureM", 0.1), "back", O("tiltDeg", 10)));
            cs = Compiler.Compile(Sys(tilted), spec);
            Assert.True(cs.Warnings.Any(w => w.Contains("tracked Gaussian beam only") && w.Contains("spatial grid")), "tilted curved faces on a spatial grid: warning: " + string.Join(" | ", cs.Warnings));
            var tir = O("id", "b", "type", "bulk", "material", "FusedSilica", "lengthM", 5e-3, "faces", O("front", O("fresnel", false), "back", O("tiltDeg", 50, "radiusOfCurvatureM", 0.1, "fresnel", false)));
            string thrown = null; CompiledRun tc = null;
            try { tc = Compiler.Compile(Sys(tir), spec); } catch (Exception ex) { thrown = ex.Message; }
            Assert.True(thrown != null && thrown.Contains("total internal reflection") || tc != null && tc.Warnings.Any(w => w.Contains("totally internally reflected")),
                "TIR at the curved back face is an error or a warning: " + (thrown ?? string.Join(" | ", tc.Warnings)));
        }

        // ------------------------------------------------------------------------------------------ ghosts of curved faces (S2.4)

        [Test(Reference = "Gaussian mode overlap eta = 4 Im(p1) Im(p2) / |p1 - conj(p2)|^2, p = 1 / q (Kogelnik, Appl. Opt. 4, 1562 (1965)): flat coincident waists 1 and 1.5 mm give 4 / (2/3 + 3/2)^2 = 0.8521; equal waists displaced by dz give 1 / (1 + (dz / 2 zR)^2)", Tolerance = "1e-12")]
        public void GaussianOverlap_MatchesTheClosedForms()
        {
            Complex Q(double w) => new Complex(0, Math.PI * w * w / Lam);
            Assert.Close(4 / Math.Pow(2.0 / 3 + 1.5, 2), FaceCurvature.GaussianOverlap(Q(1e-3), Q(1.5e-3)), 1e-12, 0, "1 mm against 1.5 mm");
            Assert.Close(0.8520710059171598, FaceCurvature.GaussianOverlap(Q(1.5e-3), Q(1e-3)), 1e-12, 0, "symmetric, 0.8521");
            double zr = Q(0.3e-3).Imaginary;
            foreach (double dz in new[] { 0.1 * zr, zr, 3.7 * zr })
                Assert.Close(1 / (1 + Math.Pow(dz / (2 * zr), 2)), FaceCurvature.GaussianOverlap(Q(0.3e-3), Q(0.3e-3) + dz), 1e-12, 0, "displaced by " + dz / zr + " zR");
            Assert.Close(1.0, FaceCurvature.GaussianOverlap(Q(0.3e-3) + 0.2, Q(0.3e-3) + 0.2), 1e-12, 0, "identical beams");
        }

        [Test(Reference = "ghost of a meniscus by hand ABCD in reduced units: main beam at the back vertex (front face 1 / q^' = 1 / q^ - (n - n_air) / R1, L / n); ghost = back face as a mirror from inside C = +2 n / R2, L / n, front face as a mirror C = -2 n / R1, L / n (per order); field overlap sqrt(eta) of a round beam; the loss budget closes", Tolerance = "1e-12 (overlap), 1e-12 (budget)")]
        public void GhostOfAMeniscus_HasTheQMismatchOverlap_AndTheBudgetCloses()
        {
            double w0b = 0.4e-3, L = 5e-3, R1 = 0.05, R2 = 0.08, w0 = W(Lam), na = Air.IndexAt(w0), n = Fs.IndexAt(w0);
            var spec = Spec(Gauss(Lam, 200e-15, 1e-9), O("inputBeam", O("kind", "gaussian", "w0M", w0b)));
            JsonObject El(JsonValue ghosts) => O("id", "b", "type", "bulk", "material", "FusedSilica", "lengthM", L, "faces", O("front", O("radiusOfCurvatureM", R1), "back", O("radiusOfCurvatureM", R2)), "ghosts", ghosts);
            var ce = Compiler.Compile(Sys(El(O("orders", 2))), spec).Elements[0];
            var gt = ce.Post.OfType<GhostTerm>().Single();
            var qm = Abcd(new Complex(0, Math.PI * w0b * w0b / Lam), 1, 0, -(n - na) / R1, 1) + L / n;
            var qg = qm;
            for (int k = 1; k <= 2; k++)
            {
                qg = Abcd(qg, 1, 0, 2 * n / R2, 1) + L / n;
                qg = Abcd(qg, 1, 0, -2 * n / R1, 1) + L / n;
                var p1 = 1 / qm; var p2 = 1 / qg; var d = p1 - Complex.Conjugate(p2);
                double eta = 4 * p1.Imaginary * p2.Imaginary / (d.Real * d.Real + d.Imaginary * d.Imaginary);
                Assert.Close(Math.Sqrt(eta), gt.OverlapOfOrder(k), 1e-12, 0, "field overlap of order " + k);
                if (k == 1) Assert.Less(eta, 0.99, "the curved faces defocus the ghost (the reference can tell)");
            }
            // satellite level: the same ghost with overlap 1, times the power overlap eta
            var one = Compiler.Compile(Sys(El(O("orders", 2, "overlap", 1.0))), spec).Elements[0];
            Assert.Close(one.Satellites[0].Level * gt.OverlapOfOrder(1) * gt.OverlapOfOrder(1), ce.Satellites[0].Level, 1e-12, 0, "satellite level x eta");
            var r = Go(Sys(El(O("orders", 2))), spec);
            double closure = Math.Abs(r.Input.TotalEnergyJ() - r.Output.TotalEnergyJ() - r.Records.Sum(x => x.LossJ.Values.Sum())) / r.Input.TotalEnergyJ();
            Assert.Less(closure, 1e-12, "loss budget closes");
        }

        [Test(Reference = "closed form: plano-convex / plano-concave element, the main beam's waist (reduced Rayleigh range b = pi w0^2 / lambda) at the back vertex; the ghost reflects from the back face (reduced power C = 2 n / R2) and crosses 2 L / n back to the back vertex, so with s = C b and delta = 2 L / (n b): q^_ghost / b = (s + i) / (1 + s^2) + delta and eta = 4 Im q1 Im q2 / |q1 - conj q2|^2 = 4 (1 + s^2) / [(s + delta (1 + s^2))^2 + (2 + s^2)^2] (s = 0: the displaced-waist 1 / (1 + (L / (n b))^2))", Tolerance = "1e-10 (rounding of the index)")]
        public void GhostOfAPlanoCurvedElement_WithTheWaistAtTheBackVertex_HasTheClosedFormOverlap()
        {
            double w0b = 0.3e-3, L = 10e-3, n = Fs.IndexAt(W(Lam)), b = Math.PI * w0b * w0b / Lam;
            // the input waist lies L / n (reduced) behind the flat front face: inside the glass it is at the back vertex
            var spec = Spec(Gauss(Lam, 200e-15, 1e-9), O("inputBeam", O("kind", "gaussian", "w0M", w0b, "zWaistM", L / n)));
            foreach (double R2 in new[] { 0.08, -0.05, 0.5 })
            {
                var ce = Compiler.Compile(Sys(O("id", "b", "type", "bulk", "material", "FusedSilica", "lengthM", L, "faces", O("back", O("radiusOfCurvatureM", R2)), "ghosts", true)), spec).Elements[0];
                double s1 = 2 * n / R2 * b, delta = 2 * L / (n * b), q = 1 + s1 * s1;
                double eta = 4 * q / (Math.Pow(s1 + delta * q, 2) + Math.Pow(2 + s1 * s1, 2));
                Assert.Close(Math.Sqrt(eta), ce.Post.OfType<GhostTerm>().Single().OverlapOfOrder(1), 1e-10, 0, "field overlap, R2 = " + R2 + " m (eta = " + eta.ToString("G5") + ")");
            }
        }

        [Test(Reference = "Brewster-cut element with a curved back face, by hand ABCD in reduced units (Kogelnik et al., IEEE JQE 8, 373 (1972)): the flat front face at Brewster's angle scales the tangential q^ by (cos th2 / cos th1)^2 (sagittal unchanged), the beam crosses its path L (lengthM, the carrier's path; the plate thickness is L cos th2) as L / n in both axes; the ghost reflects from the back face at th2 inside with C = 2 n / (R cos th2) tangential and 2 n cos th2 / R sagittal, crosses L / n, reflects from the flat front face, crosses L / n; per round trip the displaced exit point shortens the air path by 2 L sin^2(th1) / n outside (times a^2 inside for the tangential axis, a = cos th2 / cos th1; etalon phase of GhostDefocusTests); overlap (eta_x eta_y)^(1/4) times exp(-Re(a1* a2 / (a1* + a2)) s^2) for the sideways shift s = 2 L cos th2 tan th2 cos th1 (times a inside; a_j = i k / (2 q_j), the Gaussian overlap integral), scaled by (w0 / beamRadiusM)^2", Tolerance = "1e-10")]
        public void GhostOfABrewsterElementWithACurvedBackFace_MatchesAHandAbcd()
        {
            double w0b = 0.4e-3, L = 8e-3, R2 = 0.06, wB = 0.5e-3, w0 = W(Lam), na = Air.IndexAt(w0), n = Fs.IndexAt(w0);
            var spec = Spec(Gauss(Lam, 200e-15, 1e-9), O("inputBeam", O("kind", "gaussian", "w0M", w0b)));
            var faces = O("front", O("tiltDeg", "brewster"), "back", O("tiltDeg", "brewster", "radiusOfCurvatureM", R2));
            var ce = Compiler.Compile(Sys(O("id", "b", "type", "bulk", "material", "FusedSilica", "lengthM", L, "faces", faces, "ghosts", O("beamRadiusM", wB))), spec).Elements[0];
            double th1 = Math.Atan(n / na), th2 = Math.Asin(na * Math.Sin(th1) / n), a = Math.Cos(th2) / Math.Cos(th1);
            Complex q0 = new Complex(0, Math.PI * w0b * w0b / Lam);
            Complex qx = q0 * a * a + L / n, qy = q0 + L / n;
            Complex Ghost(Complex q, double cBack) { q = Abcd(q, 1, 0, cBack, 1) + L / n; return q + L / n; }
            Complex gx = Ghost(qx, 2 * n / (R2 * Math.Cos(th2))), gy = Ghost(qy, 2 * n * Math.Cos(th2) / R2);
            double air = 2 * L * Math.Sin(th1) * Math.Sin(th1) / n;
            gx -= air * a * a; gy -= air;
            double ex = FaceCurvature.GaussianOverlap(qx, gx), ey = FaceCurvature.GaussianOverlap(qy, gy);
            double shift = 2 * L * Math.Cos(th2) * Math.Tan(th2) * Math.Cos(th1);
            // the displaced Gaussian integral of exp(-a1* x^2) exp(-a2 (x - s)^2), x tangential, inside the element
            Complex a1 = Complex.Conjugate(Complex.ImaginaryOne * Math.PI / (Lam * qx)), a2 = Complex.ImaginaryOne * Math.PI / (Lam * gx);
            double expected = Math.Pow(ex * ey, 0.25) * Math.Exp(-(a1 * a2 / (a1 + a2)).Real * Math.Pow(a * shift * w0b / wB, 2));
            Assert.Less(Math.Pow(ex * ey, 0.25), 0.999, "the curved back face defocuses the ghost (the reference can tell)");
            Assert.Close(expected, ce.Post.OfType<GhostTerm>().Single().OverlapOfOrder(1), 1e-10, 0, "field overlap of the Brewster element's ghost");
        }

        [Test(Reference = "flat faces at normal incidence: shift / tilt overlap (1) times the defocus of the extra 2 L / n (Gaussian coupling of q and q + 2 L / n); M^2 > 1 or ghosts.overlap: the q-mismatch overlap is not used", Tolerance = "exact")]
        public void GhostOverlap_FlatFacesMSquaredAndGivenOverlap_KeepTheOldFormula()
        {
            var spec = Spec(Gauss(Lam, 200e-15, 1e-9), O("inputBeam", O("kind", "gaussian", "w0M", 0.4e-3)));
            double Ov(JsonObject faces, JsonValue ghosts, Specs.RunSpec sp = null) =>
                Compiler.Compile(Sys(O("id", "b", "type", "bulk", "material", "FusedSilica", "lengthM", 5e-3, "faces", faces, "ghosts", ghosts)), sp ?? spec).Elements[0].Post.OfType<GhostTerm>().Single().OverlapOfOrder(1);
            var curved = O("front", O("radiusOfCurvatureM", 0.05), "back", O("radiusOfCurvatureM", 0.08));
            var flat = Compiler.Compile(Sys(O("id", "b", "type", "bulk", "material", "FusedSilica", "lengthM", 5e-3, "faces", O("front", "fresnel", "back", "fresnel"), "ghosts", true)), spec).Elements[0];
            double extra = 2 * 5e-3 / Materials.MaterialLibrary.BuiltIn("FusedSilica").IndexAt(2 * Math.PI * 299792458.0 / Lam);
            var q = flat.BeamOut;
            double defocus = Math.Pow(Optics.FaceCurvature.GaussianOverlap(q.Qx, q.Qx + extra) * Optics.FaceCurvature.GaussianOverlap(q.Qy, q.Qy + extra), 0.25);
            Assert.True(flat.Post.OfType<GhostTerm>().Single().OverlapOfOrder(1) == defocus && defocus < 1, "flat faces, normal incidence: the defocus alone");
            Assert.True(Ov(curved, O("overlap", 0.7)) == 0.7, "given overlap");
            var m2 = Spec(Gauss(Lam, 200e-15, 1e-9), O("inputBeam", O("kind", "gaussian", "w0M", 0.4e-3, "m2", 1.3)));
            Assert.True(Ov(curved, true, m2) == 1.0, "M^2 > 1: no q mismatch");
            Assert.Less(Ov(curved, true), 0.999, "the round beam does get it");
        }
    }
}
