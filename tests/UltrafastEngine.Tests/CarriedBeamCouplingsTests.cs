// CarriedBeamCouplingsTests.cs -- the couplings (spatial / angular dispersion) of the Kerr-lensed carried beam, and a spatial element after it.
//
// A single-pass grating pair gives the beam a spatial chirp E. A short kerrLens element after it is a thin lens of focal length
// f (1 / f = c n2 L I0 / w^2, I0 = 2 P / (pi wx wy)), so the carried angular dispersion gains -E / f over the compile-time one (thin-lens ray
// optics: each frequency's ray, displaced by E dw, is bent towards the axis of the intensity). The coupling report of the element uses the
// carried beam, and a spatial element that starts from the tracked beam starts from the carried one. Main class: CarriedBeamCouplingsTests.

using System;
using System.Linq;
using UltrafastEngine.Engine;
using UltrafastEngine.Optics;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Kerr lens of the 1-D beam")]
    public class CarriedBeamCouplingsTests
    {
        private const double Lam = 1030e-9, N = 1.45, N2 = 2.7e-20, L = 20e-6;

        private static RunResult Run(double w0, params JsonValue[] elements)
        {
            var o = O("format", "ultrafast-system", "version", 2, "name", "carried couplings", "materials", O("flat", FlatMaterial(0, N), "one", FlatMaterial(0, 1.0)));
            o.Set("elements", new JsonArray(elements));
            return Go(SystemDescription.FromJson(o), Spec(Gauss(Lam, 300e-15, 0.5e-6), O("inputBeam", O("kind", "gaussian", "w0M", w0), "physics", O("beamTracking", "on"))));
        }

        private static JsonObject Cell(double lengthM) =>
            O("id", "cell", "type", "bulk", "material", "flat", "lengthM", lengthM, "n2", N2, "selfSteepening", false, "raman", false, "kerrLens", "peak");

        private static JsonObject Pair() => O("id", "pair", "type", "gratingPair", "linesPerMm", 1000.0, "aoiDeg", 45.0, "separationM", 0.05, "passes", 1);

        [Test(Reference = "thin-lens ray optics: a lens of focal length f on a spatially chirped beam gives F' = F - E / f, 1 / f = n2 L I0 / w^2 (outside the medium), I0 = 2 P / (pi wx wy)", Tolerance = "1e-3 (O(L / zR))")]
        public void SpatialChirpThroughAKerrLens_GainsAngularDispersionMinusEOverF()
        {
            var r = Run(200e-6, Pair(), Cell(L));
            var ce = r.Compiled.Elements.First(e => e.Id == "cell");
            var carried = r.CarriedBeams["cell"];
            double p = r.Records.First(x => x.Id == "cell").Values["kerrLensPowerW"];
            double wx = ce.BeamIn.RadiusX, wy = ce.BeamIn.RadiusY, i0 = 2 * p / (Math.PI * wx * wy);
            Assert.Greater(Math.Abs(ce.BeamIn.Ex), 1e-20, "set-up: the pair gives a spatial chirp");
            Assert.Close(-ce.BeamIn.Ex * N2 * L * i0 / (wx * wx), carried.Fx - ce.BeamOut.Fx, 1e-3, 0, "F_carried - F_compile = -E / f");
            Assert.Close(0, carried.Fy - ce.BeamOut.Fy, 0, 1e-30, "no coupling in y");
        }

        [Test(Reference = "Couplings.PulseFrontTilt of the carried beam, called directly", Tolerance = "1e-12")]
        public void CouplingReport_UsesTheCarriedBeam()
        {
            var r = Run(200e-6, Pair(), Cell(0.08));
            var carried = r.CarriedBeams["cell"];
            double direct = Couplings.PulseFrontTilt(carried, r.At["cell"], true);
            double compiled = Couplings.PulseFrontTilt(r.Compiled.Elements.First(e => e.Id == "cell").BeamOut, r.At["cell"], true);
            Assert.Close(direct, r.Records.First(x => x.Id == "cell").Values["trackedPulseFrontTiltXSPerM"], 1e-12, 0, "record = carried beam");
            Assert.Greater(Math.Abs(compiled / direct - 1), 1e-4, "set-up: the compile-time beam has another tilt (far above the 1e-12 tolerance, so the test can tell)");
        }

        [Test(Reference = "the carried beam's radius at the start of the element, and, after 0.02 m of propagation in n = 1, its radius from q + 0.02 m (which checks the curvature; a short path, since the spatial propagator is non-paraxial and the Gaussian q is not)", Tolerance = "1e-6")]
        public void SpatialElementAfterKerrLens_StartsFromTheCarriedBeam()
        {
            foreach (double z in new[] { 1e-9, 0.02 })
            {
                var r = Run(100e-6, Cell(0.04), O("id", "lens", "type", "lens", "focalLengthM", 0.3), O("id", "gap", "type", "gap", "lengthM", 0.1),
                    O("id", "x", "type", "bulk", "material", "one", "lengthM", z, "transverse", O("model", "radial", "points", 128, "extentFactor", 8.0)));
                var q = r.CarriedBeams["gap"];
                var at = q.Qx + z;
                double expected = Math.Sqrt(-Lam / (Math.PI * (1 / at).Imaginary));
                var (wx, _) = r.At["x"].Profile.SecondMomentRadius();
                Assert.Close(expected, wx, 1e-6, 0, "second-moment radius after " + z + " m");
                Assert.True(r.Records.First(e => e.Id == "x").Notes.Any(nt => nt.Contains("Kerr-lensed beam carried from 'cell'")), "a note says which beam");
                var tracked = r.Compiled.Elements.First(e => e.Id == "gap").BeamOut.Qx + z;
                Assert.Greater(Math.Abs(Math.Sqrt(-Lam / (Math.PI * (1 / tracked).Imaginary)) / expected - 1), 1e-2, "set-up: the compile-time beam differs");
            }
        }
    }
}
