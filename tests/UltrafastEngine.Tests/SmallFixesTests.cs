// Small fixes from the limitation triage (D2): the warning for a carrier-resolved run with selfSteepening off, and the aperture
// decentre in the wavelength-dependent branch. (The cubic-crystal critical-power warning is in MaterialsCrystalsTests.)
using System;
using System.Linq;
using UltrafastEngine.Results;
using UltrafastEngine.Physics;
using UltrafastEngine.Serialization;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Small fixes: carrier-resolved warnings and aperture decentre")]
    public class SmallFixesTests
    {
        private static RunResult Carrier(bool steepening)
        {
            var o = O("format", "ultrafast-system", "version", 2, "name", "c");
            o.Set("elements", A(O("id", "cell", "type", "bulk", "material", "FusedSilica", "lengthM", 1e-3, "beam", O("kind", "constant", "areaM2", 1e-9))));
            return Go(UltrafastEngine.Systems.SystemDescription.FromJson(o), Spec(Gauss(800e-9, 10e-15, 1e-9),
                O("physics", O("fieldMode", "carrier", "raman", false, "selfSteepening", steepening), "grid", O("auto", false, "n", 8192, "windowS", 400e-15))));
        }

        [Test(Category = "physics", Reference = "carrier-resolved solver with selfSteepening false drives every frequency with omega0 / c, so a third harmonic that lies inside the grid is 1/3 of its physical value: the run says so (a warning, not only a note), and says nothing with selfSteepening true", Tolerance = "one warning naming selfSteepening; none when it is on")]
        public void CarrierResolved_WithoutSteepening_WarnsAboutTheHarmonicDrive()
        {
            var off = Carrier(false);
            Assert.True(off.Warnings.Any(w => w.Contains("selfSteepening") && w.Contains("third harmonic")), "warning: " + string.Join(" | ", off.Warnings));
            var on = Carrier(true);
            Assert.False(on.Warnings.Any(w => w.Contains("third harmonic")), "no warning with steepening on: " + string.Join(" | ", on.Warnings));
        }

        private static double Transmission(bool perWavelength, double decenterM)
        {
            double w = 1e-3, a = 1.2e-3;
            var el = O("id", "m", "type", "mirror", "semiDiameterM", a, "decenterXM", decenterM);
            el.Set("beamRadiusM", w);
            var o = O("format", "ultrafast-system", "version", 2, "name", "t");
            if (perWavelength) o.Set("sampling", O("wavelengthsM", JsonValue.FromArray(new[] { 799e-9, 801e-9 })));   // the clip becomes a spectral loss term
            o.Set("elements", A(el));
            var r = Go(UltrafastEngine.Systems.SystemDescription.FromJson(o), Spec(Gauss(800e-9, 100e-15, 1e-6), O("grid", O("auto", false, "n", 256, "windowS", 2e-12))));
            return r.Output.TotalEnergyJ() / r.Input.TotalEnergyJ();
        }

        [Test(Category = "physics", Reference = "round hard aperture on a Gaussian beam, decentred by d: T = 1 - Q1(2 d / w, 2 a / w) (Marcum Q); the wavelength-dependent branch of the clip must give the same transmission as the single-radius branch", Tolerance = "1e-9 between the branches; decentred T differs from centred T by more than 5 %")]
        public void RoundAperture_WavelengthDependentBranch_UsesTheDecentre()
        {
            double centred = Transmission(false, 0), decentred = Transmission(false, 0.8e-3);
            Assert.True(Math.Abs(centred - decentred) > 0.05 * centred, "the decentre matters: " + centred + " vs " + decentred);
            Assert.Close(decentred, Transmission(true, 0.8e-3), 1e-9, 0, "per-wavelength branch equals the single-radius branch");
            Assert.Close(centred, Transmission(true, 0), 1e-9, 0, "centred");
        }
    }
}
