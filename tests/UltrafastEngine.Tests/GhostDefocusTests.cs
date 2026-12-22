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

        [Test(Reference = "oblique incidence keeps the shift factor exp(-s^2 / 2 w^2), s = 2 d tan(theta_t) cos(theta), with no defocus, and says so", Tolerance = "1e-12")]
        public void ObliqueGhost_HasShiftOnly_WithANote()
        {
            double w0 = 3e-3, d = 2e-3, th = Math.PI / 4, nAir = Materials.MaterialLibrary.BuiltIn("Air").IndexAt(2 * Math.PI * 299792458.0 / Lam), tt = Math.Asin(nAir * Math.Sin(th) / 1.5);
            var c = Compiler.Compile(Sys(O("id", "p", "type", "plate", "material", "flat", "thicknessM", d, "aoiDeg", 45.0, "ghosts", true)), Run(w0));
            var ce = c.Elements[0];
            double s = 2 * d * Math.Tan(tt) * Math.Cos(th);
            double w = ce.BeamIn.RadiusX;
            // the plane of incidence defaults to y-z or x-z with the same radius for a round beam
            Assert.Close(Math.Exp(-s * s / (2 * w * w)), ce.Post.OfType<GhostTerm>().Single().OverlapOfOrder(1), 1e-9, 0, "shift factor");
            Assert.True(ce.Notes.Any(nt => nt.Contains("oblique incidence")), "a note says the defocus is left out");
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
