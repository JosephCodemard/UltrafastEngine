// CarriedBeamElementsTests.cs -- the Kerr-lensed beam carried from a kerrLens element into a crystal and a gain medium (S2.6).
//
// A kerrLens element self-focuses its beam at run time; the executor carries that beam to the later elements (Engine/CarriedBeam.cs).
// A crystal and a gain / amplifier element whose beam is the compile-time tracked one (no `beam` or `modeRadiusM` of their own) now
// work with the carried beam: the SHG efficiency of a crystal and the B-integral and output energy of a gain medium depend on the beam
// area, so the reference is the same run with the carried beam given explicitly as the element's own beam (it must agree to 1e-9),
// and the compile-time tracked beam must give a clearly different answer (the test can tell). An element with its own beam ignores
// the carried beam: a thin lens before it changes the carried beam (not the pulse), and its result must not change.
//
// Set-up: a 40 mm Kerr cell (constant index 1.45, n2 2.7e-20 m^2/W, kerrLens "peak") at about a third of the critical power, a thin
// lens and a 0.1 m gap, then the element. Main class: CarriedBeamElementsTests.

using System;
using System.Linq;
using UltrafastEngine.Crystals;
using UltrafastEngine.Engine;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Kerr lens of the 1-D beam")]
    public class CarriedBeamElementsTests
    {
        private const double Lam = 1030e-9, Energy = 1.5e-6;

        private static RunResult Run(JsonObject last, double lensF, bool kerrLens = true)
        {
            var o = O("format", "ultrafast-system", "version", 2, "name", "carried beam into an element", "materials", O("flat", FlatMaterial(0, 1.45)));
            var cell = O("id", "cell", "type", "bulk", "material", "flat", "lengthM", 0.04, "n2", 2.7e-20, "selfSteepening", false, "raman", false);
            if (kerrLens) cell.Set("kerrLens", "peak");
            o.Set("elements", new JsonArray(new JsonValue[] { cell, O("id", "lens", "type", "lens", "focalLengthM", lensF), O("id", "gap", "type", "gap", "lengthM", 0.1), last }));
            return Go(SystemDescription.FromJson(o), Spec(Gauss(Lam, 300e-15, Energy), O("inputBeam", O("kind", "gaussian", "w0M", 100e-6), "physics", O("beamTracking", "on"))));
        }

        private static JsonObject Crystal(JsonObject beam = null)
        {
            var x = O("id", "x", "type", "crystal", "crystal", "BBO", "lengthM", 1e-3, "cut", "auto", "interaction", O("process", "shg", "type", "I"), "chi3", false, "output", "sh");
            if (beam != null) x.Set("beam", beam);
            return x;
        }

        private static JsonObject Gain(double modeRadiusM = double.NaN)
        {
            var g = O("id", "x", "type", "gain", "medium", "Yb:YAG", "lengthM", 3e-3, "slices", 16, "inversion", O("smallSignalGain", 3.0), "spm", true);
            if (!double.IsNaN(modeRadiusM)) g.Set("modeRadiusM", modeRadiusM);
            return g;
        }

        private static JsonObject Amplifier(double modeRadiusM = double.NaN)
        {
            var g = O("id", "x", "type", "amplifier", "geometry", "multipass", "passes", 2, "medium", "Yb:YAG", "lengthM", 3e-3, "slices", 16, "inversion", O("smallSignalGain", 2.0, "wavelengthM", Lam), "spm", true);
            if (!double.IsNaN(modeRadiusM)) g.Set("modeRadiusM", modeRadiusM);
            return g;
        }

        /// <summary>A Gaussian beam model written out as an element's own beam, with its Rayleigh ranges stated (no index or wavelength rescaling).</summary>
        private static JsonObject BeamJson(Physics.GaussianBeam b) =>
            O("kind", "gaussian", "w0XM", b.W0X, "w0YM", b.W0Y, "zWaistXM", b.ZwX, "zWaistYM", b.ZwY, "zRayleighXM", b.ZrX, "zRayleighYM", b.ZrY);

        private static ElementRecord Rec(RunResult r, string id) => r.Records.First(x => x.Id == id);

        [Test(Category = "crystal", Reference = "the same run with the carried Kerr-lensed beam (q at the crystal's entrance, r.CarriedBeams of the gap, as a Gaussian in the crystal's tracking index) given as the crystal's own beam", Tolerance = "1e-9 (the same beam model, so the same arithmetic); the compile-time tracked beam differs by more than 5 %")]
        public void Crystal_WithTheTrackedBeam_UsesTheCarriedKerrLensedBeam()
        {
            var r = Run(Crystal(), 0.3);
            Assert.True(r.CarriedBeams.ContainsKey("gap"), "the Kerr-lensed beam is carried to the crystal");
            var ce = r.Compiled.Elements.First(e => e.Id == "x"); var xe = (CrystalElement)ce.Active;
            Assert.True(xe.BeamFromTracking, "set-up: the crystal's beam is the tracked one");
            var carried = r.CarriedBeams["gap"].ToModel(xe.TrackedIndex);
            var own = Run(Crystal(BeamJson(carried)), 0.3);
            double eta = Rec(r, "x").Values["conversionEfficiency"], etaOwn = Rec(own, "x").Values["conversionEfficiency"];
            Assert.Close(etaOwn, eta, 1e-9, 0, "SHG efficiency with the carried beam = with the same beam given as the crystal's own");
            Assert.Close(Rec(own, "x").EnergyOutJ, Rec(r, "x").EnergyOutJ, 1e-9, 0, "output energy");
            Assert.True(Rec(r, "x").Notes.Any(nt => nt.Contains("Kerr-lensed beam carried from 'cell'")), "a note says which beam the crystal used");
            // observed: 0.16065 with the carried beam and with it given as the crystal's own (bit-identical); 0.12627 with the compile-time beam
            var compiled = Run(Crystal(BeamJson(xe.Beam as Physics.GaussianBeam)), 0.3);
            double etaCompiled = Rec(compiled, "x").Values["conversionEfficiency"];
            Assert.Greater(Math.Abs(etaCompiled / eta - 1), 0.05, "the compile-time tracked beam gives another efficiency (" + etaCompiled.ToString("G4") + " against " + eta.ToString("G4") + "), so the test can tell");
        }

        [Test(Category = "gain", Reference = "the same run with modeRadiusM equal to the carried Kerr-lensed beam's radius where the medium starts (the radius a 1-D gain medium takes from the tracked beam)", Tolerance = "1e-9 (the same radius); the compile-time tracked beam differs by more than 5 % in B")]
        public void Gain_WithTheTrackedBeam_UsesTheCarriedKerrLensedBeam()
        {
            var r = Run(Gain(), 0.3);
            Assert.True(r.CarriedBeams.ContainsKey("gap"), "the Kerr-lensed beam is carried to the gain medium");
            var c = r.CarriedBeams["gap"];
            var own = Run(Gain(Math.Sqrt(c.RadiusX * c.RadiusY)), 0.3);
            var a = Rec(r, "x"); var b = Rec(own, "x");
            Assert.Close(b.BIntegralRad, a.BIntegralRad, 1e-9, 0, "B with the carried beam = with its radius given as modeRadiusM");
            Assert.Close(b.EnergyOutJ, a.EnergyOutJ, 1e-9, 0, "output energy (saturation depends on the area)");
            // observed: B 0.041619 rad with the carried beam and with its radius as modeRadiusM (bit-identical); 0.031473 rad with the compile-time beam
            var t = r.Compiled.Elements.First(e => e.Id == "x"); var tb = t.BeamInside ?? t.BeamIn;
            var compiled = Run(Gain(Math.Sqrt(tb.RadiusX * tb.RadiusY)), 0.3);
            Assert.Greater(Math.Abs(Rec(compiled, "x").BIntegralRad / a.BIntegralRad - 1), 0.05, "the compile-time tracked beam gives another B (" + Rec(compiled, "x").BIntegralRad.ToString("G4") + " against " + a.BIntegralRad.ToString("G4") + " rad), so the test can tell");
        }

        [Test(Category = "gain", Reference = "the same run with modeRadiusM equal to the carried Kerr-lensed beam's radius where the amplifier starts", Tolerance = "1e-9 (the same radius); the compile-time tracked beam differs by more than 5 % in B")]
        public void Amplifier_WithTheTrackedBeam_UsesTheCarriedKerrLensedBeam()
        {
            var r = Run(Amplifier(), 0.3);
            Assert.True(r.CarriedBeams.ContainsKey("gap"), "the Kerr-lensed beam is carried to the amplifier");
            var c = r.CarriedBeams["gap"];
            var own = Run(Amplifier(Math.Sqrt(c.RadiusX * c.RadiusY)), 0.3);
            var a = Rec(r, "x"); var b = Rec(own, "x");
            Assert.Close(b.BIntegralRad, a.BIntegralRad, 1e-9, 0, "B with the carried beam = with its radius given as modeRadiusM");
            Assert.Close(b.EnergyOutJ, a.EnergyOutJ, 1e-9, 0, "output energy (saturation depends on the area)");
            var t = r.Compiled.Elements.First(e => e.Id == "x"); var tb = t.BeamInside ?? t.BeamIn;
            var compiled = Run(Amplifier(Math.Sqrt(tb.RadiusX * tb.RadiusY)), 0.3);
            Assert.Greater(Math.Abs(Rec(compiled, "x").BIntegralRad / a.BIntegralRad - 1), 0.05, "the compile-time tracked beam gives another B (" + Rec(compiled, "x").BIntegralRad.ToString("G4") + " against " + a.BIntegralRad.ToString("G4") + " rad), so the test can tell");
        }

        [Test(Category = "crystal", Reference = "an element's own beam is kept: a thin lens before it changes the carried beam but not the pulse, so its result must not change", Tolerance = "1e-12; with the tracked beam the same lens change moves the gain medium's B by more than 5 %")]
        public void ElementsWithTheirOwnBeam_IgnoreTheCarriedBeam()
        {
            var beam = O("kind", "gaussian", "w0M", 150e-6);
            double e1 = Rec(Run(Crystal(beam), 0.3), "x").Values["conversionEfficiency"], e2 = Rec(Run(Crystal(beam), -0.05), "x").Values["conversionEfficiency"];
            Assert.Close(e1, e2, 1e-12, 0, "crystal with its own beam: SHG efficiency does not follow the carried beam");
            double b1 = Rec(Run(Gain(150e-6), 0.3), "x").BIntegralRad, b2 = Rec(Run(Gain(150e-6), -0.05), "x").BIntegralRad;
            Assert.Close(b1, b2, 1e-12, 0, "gain medium with modeRadiusM: B does not follow the carried beam");
            // observed with the tracked beam: B 0.04162 rad (f = 0.3 m) and 0.02649 rad (f = -0.05 m)
            double t1 = Rec(Run(Gain(), 0.3), "x").BIntegralRad, t2 = Rec(Run(Gain(), -0.05), "x").BIntegralRad;
            Assert.Greater(Math.Abs(t1 / t2 - 1), 0.05, "set-up: with the tracked beam the lens does change the gain medium's B (" + t1.ToString("G4") + " / " + t2.ToString("G4") + " rad)");
        }
    }
}
