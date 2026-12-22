// GhostDefocusTests.cs -- the defocus of a flat-face ghost's extra path in its overlap with the main beam.
//
// Flat faces reflect without power, so after k internal round trips the ghost is the main beam after an extra reduced length 2 k L / n. Its
// field overlap with the main beam at normal incidence is [1 + (k L / (n zR))^2]^(-1/2) for a round beam of reduced Rayleigh range zR
// (Gaussian coupling, Kogelnik, Appl. Opt. 4, 1562 (1965)). Main class: GhostDefocusTests.

using System;
using System.Linq;
using UltrafastEngine.Engine;
using UltrafastEngine.Optics;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Components: beam tracking, ND filters, plates and ghosts, polarisers, Faraday rotators, waveplates, chirped mirrors, aberrations, pedestals")]
    public class GhostDefocusTests
    {
        private const double Lam = 1030e-9;

        private static SystemDescription Sys(params JsonValue[] elements)
        {
            var o = O("format", "ultrafast-system", "version", 2, "name", "ghost defocus", "materials", O("flat", FlatMaterial(0, 1.5)));
            o.Set("elements", new JsonArray(elements));
            return SystemDescription.FromJson(o);
        }

        private static UltrafastEngine.Specs.RunSpec Run(double w0, double energyJ = 1e-9) =>
            Spec(Gauss(Lam, 300e-15, energyJ), O("inputBeam", O("kind", "gaussian", "w0M", w0), "physics", O("beamTracking", "on")));

        private static GhostTerm Ghost(double w0, JsonObject element) =>
            Compiler.Compile(Sys(element), Run(w0)).Elements[0].Post.OfType<GhostTerm>().Single();

        private static JsonObject Slab(double lengthM) => O("id", "s", "type", "bulk", "material", "flat", "lengthM", lengthM, "ghosts", O("orders", 3));

        [Test(Reference = "Gaussian coupling of q and q + 2 k L / n: field overlap [1 + (k L / (n zR))^2]^(-1/2), zR = pi w0^2 / lambda", Tolerance = "1e-12")]
        public void FlatFaceGhost_OverlapIsTheDefocusFormula()
        {
            double w0 = 30e-6, L = 0.01, zr = Math.PI * w0 * w0 / Lam;
            var g = Ghost(w0, Slab(L));
            for (int k = 1; k <= 3; k++) Assert.Close(1 / Math.Sqrt(1 + Math.Pow(k * L / (1.5 * zr), 2)), g.OverlapOfOrder(k), 1e-12, 0, "order " + k);
            var plate = Ghost(w0, O("id", "p", "type", "plate", "material", "flat", "thicknessM", L, "aoiDeg", 0.0, "ghosts", true));
            Assert.Close(1 / Math.Sqrt(1 + Math.Pow(L / (1.5 * zr), 2)), plate.OverlapOfOrder(1), 1e-12, 0, "plate at normal incidence");
        }

        [Test(Reference = "a 1 mm beam: the ghost's defocus over 3 mm of glass is negligible (overlap 1 - 2e-7)", Tolerance = "1e-6")]
        public void FlatGhost_LargeBeam_Unchanged()
        {
            Assert.Close(1, Ghost(1e-3, Slab(3e-3)).OverlapOfOrder(1), 1e-6, 0, "bulk");
        }

        // Derivation of the oblique reference. A parallel plate multiplies each plane wave of the main beam by exp(i phi) per ghost round trip,
        // phi = 2 d kz_plate = 2 d sqrt(n^2 k0^2 - kx_p^2 - ky^2), with the wave of transverse wavenumbers (kx, ky) about the beam axis in the
        // outside medium (k = n_out k0) and kx_p = kx cos(theta) + kz sin(theta), kz = sqrt(k^2 - kx^2 - ky^2), its component along the plate.
        // A free path of reduced length B has the phase -B (kx^2 + ky^2) / (2 k0), so B = -k0 d^2 phi / dk^2 per axis. Below, the second
        // derivatives are taken numerically (five-point stencil, k0 = 1, d = 1), independently of the engine's closed form.
        private static (double T, double S) EtalonDefocus(double theta, double n, double nOut)
        {
            double Phi(double kx, double ky)
            {
                double kz = Math.Sqrt(nOut * nOut - kx * kx - ky * ky), along = kx * Math.Cos(theta) + kz * Math.Sin(theta);
                return 2 * Math.Sqrt(n * n - along * along - ky * ky);
            }
            double h = 2e-3;
            double Second(Func<double, double> f) => (-f(2 * h) + 16 * f(h) - 30 * f(0) + 16 * f(-h) - f(-2 * h)) / (12 * h * h);
            return (-Second(x => Phi(x, 0)), -Second(y => Phi(0, y)));
        }

        /// <summary>Field overlap of the order-k ghost from the exit beam and the numerical etalon phase (x in the plane of incidence).</summary>
        private static double EtalonOverlap(BeamState exit, double theta, double d, int k)
        {
            double om = 2 * Math.PI * 299792458.0 / Lam;
            var (t, s) = EtalonDefocus(theta, 1.5, Materials.MaterialLibrary.BuiltIn("Air").IndexAt(om));
            double bt = k * d * t, bs = k * d * s;
            return Math.Pow(FaceCurvature.GaussianOverlap(exit.Qx, exit.Qx + bt) * FaceCurvature.GaussianOverlap(exit.Qy, exit.Qy + bs), 0.25);
        }

        private static double Shift(double theta, double d)
        {
            double nAir = Materials.MaterialLibrary.BuiltIn("Air").IndexAt(2 * Math.PI * 299792458.0 / Lam);
            return 2 * d * Math.Tan(Math.Asin(nAir * Math.Sin(theta) / 1.5)) * Math.Cos(theta);
        }

        private static double ThetaT(double theta) => Math.Asin(Materials.MaterialLibrary.BuiltIn("Air").IndexAt(2 * Math.PI * 299792458.0 / Lam) * Math.Sin(theta) / 1.5);

        [Test(Reference = "second derivatives of the exact plane-wave etalon phase 2 d sqrt(n^2 k0^2 - kx_p^2 - ky^2) in beam coordinates (numerical), times the shift factor exp(-s^2 / 2 w^2)", Tolerance = "1e-8 (finite differences)")]
        public void TiltedPlateGhost_TangentialAndSagittalDefocus()
        {
            double d = 5e-3, wShift = 5e-3;
            foreach (double deg in new[] { 30.0, 45.0, 70.0 })
            {
                double th = deg * Math.PI / 180, s = Shift(th, d);
                var ce = Compiler.Compile(Sys(O("id", "p", "type", "plate", "material", "flat", "thicknessM", d, "aoiDeg", deg, "ghosts", O("orders", 2, "beamRadiusM", wShift))), Run(30e-6)).Elements[0];
                for (int k = 1; k <= 2; k++)
                {
                    double expected = EtalonOverlap(ce.BeamOut, th, d, k) * Math.Exp(-k * k * s * s / (2 * wShift * wShift));
                    Assert.Close(expected, ce.Post.OfType<GhostTerm>().Single().OverlapOfOrder(k), 1e-8, 0, deg + " deg, order " + k);
                }
            }
        }

        [Test(Reference = "an element with parallel tilted faces is the plate of thickness L cos(theta_t) (etalon phase, numerical); a back face of 1e7 m radius (the curved-face path) gives the same", Tolerance = "1e-8; 1e-6")]
        public void TiltedFaceElementGhost_FlatAndNearlyFlatBack()
        {
            double L = 5e-3, wShift = 5e-3, th = Math.PI / 6, d = L * Math.Cos(ThetaT(th));
            CompiledElement El(JsonObject back) => Compiler.Compile(Sys(O("id", "b", "type", "bulk", "material", "flat", "lengthM", L,
                "faces", O("front", O("tiltDeg", 30.0), "back", back), "ghosts", O("beamRadiusM", wShift))), Run(30e-6)).Elements[0];
            var flat = El(O("tiltDeg", 30.0));
            double expected = EtalonOverlap(flat.BeamOut, th, d, 1) * Math.Exp(-Math.Pow(Shift(th, d) / wShift, 2) / 2);
            double got = flat.Post.OfType<GhostTerm>().Single().OverlapOfOrder(1);
            Assert.Close(expected, got, 1e-8, 0, "flat tilted faces");
            Assert.Close(got, El(O("tiltDeg", 30.0, "radiusOfCurvatureM", 1e7)).Post.OfType<GhostTerm>().Single().OverlapOfOrder(1), 1e-6, 0, "nearly flat curved back face");
        }

        [Test(Reference = "the run with a kerrLens element before the slab: the ghost's field, measured in the output, has the defocus formula with the carried beam's zR (amplitude |r|^2 x overlap, |r| = (n - 1) / (n + 1))", Tolerance = "1e-9")]
        public void FlatGhost_FollowsTheCarriedBeam()
        {
            double L = 0.01, n = 1.5;
            var cell = O("id", "cell", "type", "bulk", "material", "flat", "lengthM", 0.04, "n2", 2.7e-20, "selfSteepening", false, "raman", false, "kerrLens", "peak");
            var r = Go(Sys(cell, O("id", "lens", "type", "lens", "focalLengthM", 0.02), O("id", "gap", "type", "gap", "lengthM", 0.02),
                           O("id", "x", "type", "bulk", "material", "flat", "lengthM", L, "n2", 0.0, "ghosts", true)), Run(100e-6, 0.5e-6));
            var carried = r.CarriedBeams["gap"];
            double delay = 2 * n * L / 299792458.0;
            var o = r.At["x"];
            var t = o.Grid.Time;
            var a = (System.Numerics.Complex[])o.Ax.Clone();
            UltrafastEngine.Numerics.SpectralTransform.FreqToTimeInPlace(a);
            double main = 0, ghost = 0;
            for (int i = 0; i < a.Length; i++)
            {
                double p = a[i].Real * a[i].Real + a[i].Imaginary * a[i].Imaginary;
                if (Math.Abs(t[i]) < delay / 2) main += p; else if (Math.Abs(t[i] - delay) < delay / 2) ghost += p;
            }
            double refl = Math.Pow((n - 1) / (n + 1), 2);
            double measured = Math.Sqrt(ghost / main) / refl;
            double Field(BeamState b) => Math.Pow((1 / (1 + Math.Pow(L / (n * b.Qx.Imaginary), 2))) * (1 / (1 + Math.Pow(L / (n * b.Qy.Imaginary), 2))), 0.25);
            Assert.Close(Field(carried), measured, 1e-9, 0, "overlap with the carried beam");
            Assert.Greater(Math.Abs(Field(r.Compiled.Elements.First(e => e.Id == "gap").BeamOut) / measured - 1), 1e-2, "set-up: the compile-time beam gives another overlap");
        }
    }
}
