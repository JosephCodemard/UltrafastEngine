// FaceSagTests.cs -- the sag of a conic face (Optics/FaceCurvature.Sag, FaceSpec.ConicConstant) and the validation of the
// `conicConstant` key on faces and normal-incidence mirrors (Engine/CompilerCoatedFace.cs ParseFace, Compiler.ReadMirrorConic).
//
// Reference values are written out here from the conic equation: the sphere z = R - sqrt(R^2 - r^2), the paraboloid z = r^2 / (2 R), and the
// series z = r^2 / (2 R) + (1 + kappa) r^4 / (8 R^3) + (1 + kappa)^2 r^6 / (16 R^5) + ... (expand z = c r^2 / (1 + sqrt(1 - (1 + kappa) c^2 r^2))
// in u = c r: with s = (1 + kappa) u^2, 1 / (1 + sqrt(1 - s)) = 1/2 + s/8 + s^2/16 + ...). Main class: FaceSagTests.

using System;
using System.Linq;
using UltrafastEngine.Engine;
using UltrafastEngine.Optics;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Conic face sag and the conicConstant key")]
    public class FaceSagTests
    {
        private const double Lam = 1030e-9;

        private static SystemDescription Sys(params JsonObject[] elements)
        {
            var o = O("format", "ultrafast-system", "version", 2, "name", "conic faces");
            o.Set("elements", new JsonArray(elements));
            return SystemDescription.FromJson(o);
        }

        private static string Error(JsonObject el)
        {
            try { Compiler.Compile(Sys(el), Spec(Gauss(Lam, 100e-15, 1e-9))); } catch (Exception ex) { return ex.Message; }
            return null;
        }

        private static JsonObject Bulk(JsonObject face) => O("id", "b", "type", "bulk", "material", "FusedSilica", "lengthM", 0.01, "faces", O("front", face));

        [Test(Reference = "sphere sag R - sqrt(R^2 - r^2) (exact)", Tolerance = "1e-12 relative")]
        public void Sag_OfASphere_IsRMinusSqrtRSquaredMinusRSquared()
        {
            foreach (double R in new[] { 0.1, -0.25 })
                foreach (double f in new[] { 0.01, 0.3, 0.9 })
                {
                    double r = f * Math.Abs(R), expected = R - Math.Sign(R) * Math.Sqrt(R * R - r * r);
                    Assert.Close(expected, FaceCurvature.Sag(1 / R, 1 / R, 0, r, 0), 1e-12, 0, "sphere R = " + R + " at r = " + r);
                    Assert.Close(expected, FaceCurvature.Sag(1 / R, 1 / R, 0, 0, r), 1e-12, 0, "sphere, y direction");
                }
            var face = new FaceSpec { RadiusXM = 0.1, RadiusYM = 0.1 };
            Assert.Close(0.1 - Math.Sqrt(0.01 - 0.0025), face.Sag(0.05, 0), 1e-12, 0, "FaceSpec.Sag of a sphere");
            Assert.Equal(0.0, new FaceSpec().Sag(0.3, 0.2), "a flat face has no sag");
        }

        [Test(Reference = "paraboloid sag r^2 / (2 R) (kappa = -1, exact)", Tolerance = "1e-14 relative")]
        public void Sag_OfAParaboloid_IsRSquaredOverTwoR()
        {
            foreach (double R in new[] { 0.1, -0.25, 3.0 })
                foreach (double r in new[] { 1e-3, 0.02, 0.5, 2.0 })   // the paraboloid does not end: also beyond |R|
                    Assert.Close(r * r / (2 * R), FaceCurvature.Sag(1 / R, 1 / R, -1, r, 0), 1e-14, 0, "paraboloid R = " + R + " at r = " + r);
        }

        [Test(Reference = "series of the conic sag in c r: z = r^2 / 2R + (1 + kappa) r^4 / 8R^3 + (1 + kappa)^2 r^6 / 16R^5 (derived in the file header)", Tolerance = "1e-6 relative on the deviation from the paraboloid with two terms (the next term is 5/128 (1 + kappa)^3 u^8 relative to u^4 / 8, about 3e-9 at u = 0.01)")]
        public void Sag_AtSmallRadius_FollowsTheLeadingDeviationFromTheParaboloid()
        {
            double R = 0.2, r = 0.01 * R;
            foreach (double kappa in new[] { 0.0, -0.5, 2.0, -3.0 })
            {
                double dev = FaceCurvature.Sag(1 / R, 1 / R, kappa, r, 0) - r * r / (2 * R);
                double lead = (1 + kappa) * Math.Pow(r, 4) / (8 * Math.Pow(R, 3));
                double two = lead + (1 + kappa) * (1 + kappa) * Math.Pow(r, 6) / (16 * Math.Pow(R, 5));
                Assert.Close(two, dev, 1e-6, 0, "two-term series, kappa = " + kappa);
                // the leading term alone is off by (1 + kappa) u^2 / 2 relative, 5e-5 (1 + kappa) here
                Assert.Close(lead, dev, 1e-4 * Math.Max(1, Math.Abs(1 + kappa)), 0, "leading term (1 + kappa) r^4 / 8 R^3, kappa = " + kappa);
            }
        }

        [Test(Reference = "a conic of curvature c = 1 / R with kappa > -1 ends where (1 + kappa) c^2 r^2 = 1, at r = R / sqrt(1 + kappa) (the sphere at its equator)", Tolerance = "exact")]
        public void Sag_BeyondTheEndOfTheSurface_IsNaN_AndTheEndRadiusIsNamed()
        {
            double R = 0.1;
            Assert.True(double.IsNaN(FaceCurvature.Sag(1 / R, 1 / R, 0, 1.01 * R, 0)), "a sphere has no sag beyond its radius");
            Assert.True(!double.IsNaN(FaceCurvature.Sag(1 / R, 1 / R, 0, R, 0)), "the sphere reaches its equator");
            Assert.Close(R, FaceCurvature.SurfaceEndsAtRadius(1 / R, 0), 1e-15, 0, "sphere ends at R");
            Assert.Close(R / Math.Sqrt(1.5), FaceCurvature.SurfaceEndsAtRadius(-1 / R, 0.5), 1e-15, 0, "oblate ellipsoid kappa = 0.5 ends at R / sqrt(1 + kappa)");
            double rEnd = FaceCurvature.SurfaceEndsAtRadius(1 / R, 0.5);
            Assert.True(!double.IsNaN(FaceCurvature.Sag(1 / R, 1 / R, 0.5, 0.999 * rEnd, 0)) && double.IsNaN(FaceCurvature.Sag(1 / R, 1 / R, 0.5, 1.001 * rEnd, 0)), "the sag is defined up to the named radius and not beyond");
            Assert.True(double.IsPositiveInfinity(FaceCurvature.SurfaceEndsAtRadius(1 / R, -1)) && double.IsPositiveInfinity(FaceCurvature.SurfaceEndsAtRadius(1 / R, -4)) && double.IsPositiveInfinity(FaceCurvature.SurfaceEndsAtRadius(0, 0)), "paraboloid, hyperboloid and plane do not end");
        }

        [Test(Reference = "input validation (the conicConstant key)", Tolerance = "message")]
        public void ConicConstant_OnACurvedFace_IsParsed_AndTheTrackedBeamKeepsTheParaxialCurvature()
        {
            var spec = Spec(Gauss(Lam, 100e-15, 1e-9), O("inputBeam", O("kind", "gaussian", "w0M", 0.4e-3)));
            double Rad(double kappa)
            {
                var face = O("radiusOfCurvatureM", 0.05); if (kappa != 0) face.Set("conicConstant", kappa);
                return Go(Sys(Bulk(face)), spec).Records[0].Values["trackedBeamRadiusXM"];
            }
            Assert.Equal(Rad(0), Rad(-1), "the tracked beam uses the paraxial curvature: kappa = -1 changes nothing in the tracker");
            Assert.Equal(Rad(0), Rad(-2.5), "hyperboloid: the same");
            var cr = Compiler.Compile(Sys(Bulk(O("radiusOfCurvatureM", 0.05, "conicConstant", -1.0))), spec);
            Assert.True(cr != null, "compiles");
        }

        [Test(Reference = "input validation", Tolerance = "message")]
        public void ConicConstant_OnAFlatFace_OrWithDifferentRadii_OrAsAsphere_IsAnError()
        {
            string m = Error(Bulk(O("conicConstant", -1.0)));
            Assert.True(m != null && m.Contains("conicConstant") && m.Contains("flat"), "flat face: " + m);
            m = Error(Bulk(O("radiusOfCurvatureXM", 0.05, "radiusOfCurvatureYM", 0.08, "conicConstant", -1.0)));
            Assert.True(m != null && m.Contains("conicConstant") && m.Contains("same radius"), "Rx != Ry: " + m);
            m = Error(Bulk(O("radiusOfCurvatureXM", 0.05, "conicConstant", -1.0)));
            Assert.True(m != null && m.Contains("same radius"), "a cylindrical face: " + m);
            m = Error(Bulk(O("radiusOfCurvatureM", 0.05, "asphere", O("a4", 1.0))));
            Assert.True(m != null && m.Contains("asphere") && m.Contains("1.1"), "asphere key: " + m);
            m = Error(Bulk(O("radiusOfCurvatureM", 0.05, "asphericCoefficients", A(1.0))));
            Assert.True(m != null && m.Contains("1.1"), "aspheric* key: " + m);
            m = Error(Bulk(O("radiusOfCurvatureM", 0.05, "conicConstant", "parabola")));
            Assert.True(m != null && m.Contains("Expected a number"), "not a number (the schema reader says so): " + m);
            Assert.True(Error(Bulk(O("radiusOfCurvatureM", 0.05, "conicConstant", -4.0))) == null, "a hyperboloid is allowed");
            Assert.True(Error(Bulk(O("radiusOfCurvatureM", 0.05, "conicConstant", 0.0))) == null, "kappa = 0 on a sphere is allowed");
            Assert.True(Error(Bulk(O("conicConstant", 0.0))) == null, "kappa = 0 on a flat face is the sphere's default and is allowed");
        }

        [Test(Reference = "input validation (mirror.conicConstant, normal incidence only)", Tolerance = "message")]
        public void ConicConstant_OnAMirror_NeedsNormalIncidenceAndACurvedSurface()
        {
            JsonObject Mirror(params object[] kv) => O(new object[] { "id", "m", "type", "mirror" }.Concat(kv).ToArray());
            Assert.True(Error(Mirror("radiusOfCurvatureM", 0.5, "conicConstant", -1.0)) == null, "a parabolic mirror at normal incidence compiles");
            string m1 = Error(Mirror("radiusOfCurvatureM", 0.5, "conicConstant", -1.0, "aoiDeg", 10.0));
            Assert.True(m1 != null && m1.Contains("conicConstant") && m1.Contains("normal incidence") && m1.Contains("1.1"), "oblique: " + m1);
            string m2 = Error(Mirror("conicConstant", -1.0));
            Assert.True(m2 != null && m2.Contains("flat"), "flat mirror: " + m2);
            string m3 = Error(Mirror("radiusOfCurvatureM", 0.5, "asphere", O("a4", 1.0)));
            Assert.True(m3 != null && m3.Contains("1.1"), "asphere: " + m3);
        }
    }
}
