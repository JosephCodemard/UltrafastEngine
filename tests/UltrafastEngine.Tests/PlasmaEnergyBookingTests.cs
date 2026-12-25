// PlasmaEnergyBookingTests.cs -- the energy the ionisation takes from the pulse, per electron: Ip for every ionised fraction (thin cell),
// and the apparent shortfall of a long cell as pulse depletion along z. Scalar x and circular (vector) light, carrier and envelope.
using System;
using System.Linq;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Photo-ionisation and plasma")]
    public class PlasmaEnergyBookingTests
    {
        private const double Qe = 1.602176634e-19, Area = 1e-7;
        public static RunResult Cell(double energyJ, double len, string mode = "carrier", string integ = null, bool absorption = true, string pol = "x")
        {
            var o = O("format", "ultrafast-system", "version", 2, "name", "cell", "materials", O("gas", O("gas", O("species", "Ar", "pressureBar", 1.0), "n2", 0.0)));
            var ion = O("model", "adk", "avalanche", false, "recombinationTimeS", 1e30, "collisionTimeS", 1e-3, "skipNegligible", false, "absorption", absorption);
            if (integ != null) ion.Set("integrator", integ);
            o.Set("elements", A(O("id", "cell", "type", "bulk", "material", "gas", "lengthM", len, "beam", O("kind", "constant", "areaM2", Area), "ionization", ion)));
            var phys = mode == "carrier" ? O("selfSteepening", false, "fieldMode", "carrier", "fieldHarmonic", 12) : O("selfSteepening", false);
            var run = O("format", "ultrafast-run", "version", 2, "physics", phys, "stepper", O("tolerance", 1e-10));
            run.Set("pulse", O("shape", "gaussian", "centerWavelengthM", 2e-6, "durationFwhmS", 30e-15, "energyJ", energyJ, "polarization", pol));
            return Simulation.Run(SystemDescription.FromJson(o), Specs.RunSpec.FromJson(run));
        }
        private const double IpAr = 15.760, ThinM = 1e-8;
        static double Per(RunResult r, double len) => (r.Input.TotalEnergyJ() - r.Output.TotalEnergyJ()) / (r.Records[0].Values["peakElectronDensityM3"] * Area * len) / Qe;
        /// <summary>Ionisation energy per electron (eV): the energy lost with the ionisation booked minus the same run without it (the drift energy), per electron of the peak density.</summary>
        static (double Frac, double Eff) IpPerElectron(double energyJ, double len, string mode, string pol)
        {
            var f = Cell(energyJ, len, mode, null, true, pol); var d = Cell(energyJ, len, mode, null, false, pol);
            return (f.Records[0].Values["peakIonizationFraction"], Per(f, len) - Per(d, len));
        }

        [Test(Reference = "energy conservation: every electron costs exactly Ip (argon 15.76 eV) whatever the ionised fraction; the cell is 10 nm (0.005 wavelength) thin, so the pulse is not depleted along z (the peak density of the record is the entrance density)",
            Tolerance = "1e-3 relative (the depletion error is proportional to the length, see the scaling test; at 10 nm it is a few 1e-4 of Ip)")]
        public void IonisationEnergyPerElectron_IsIp_ForEveryIonisedFraction()
        {
            foreach (var (pol, mode, e, minFrac, maxFrac) in new[] {
                ("x", "carrier", 4e-3, 0.01, 0.03), ("x", "carrier", 6e-3, 0.1, 0.3), ("x", "carrier", 1.2e-2, 0.95, 1.01),
                ("x", "env", 6e-3, 0.1, 0.3), ("rcp", "carrier", 6e-3, 0.005, 0.02), ("rcp", "carrier", 1.2e-2, 0.5, 0.7) })
            {
                var (frac, eff) = IpPerElectron(e, ThinM, mode, pol);
                Assert.True(frac > minFrac && frac < maxFrac, $"{pol} {mode} {e}: ionised fraction {frac:G3} outside [{minFrac}, {maxFrac}]");
                Assert.Close(IpAr, eff, 1e-3, 0, $"ionisation energy per electron (eV), {pol}, {mode}, fraction {frac:G3}");
            }
        }

        [Test(Reference = "the apparent shortfall of the energy per electron in a long cell is the depletion of the pulse along z (downstream slices see less light and make fewer electrons than the entrance density the record reports): it vanishes in proportion to the length",
            Tolerance = "shortfall ratio of cells 4x apart 4 +- 12 %")]
        public void LongCellShortfall_IsPulseDepletion_ProportionalToLength()
        {
            // measured (linear light, 2 um, 30 fs, 6 mJ in 1e-7 m2, 19.7 % ionised): shortfall 1.486 / 0.405 / 0.104 / 0.025 eV at 20 / 5 / 1.25 / 0.3 um
            double Short(double len) => IpAr - IpPerElectron(6e-3, len, "carrier", "x").Eff;
            double s1 = Short(5e-6), s2 = Short(1.25e-6), s3 = Short(3.125e-7);
            Assert.Greater(s1, 0.2, "the shortfall exists in a 5 um cell");
            Assert.Close(4.0, s1 / s2, 0.12, 0, "shortfall ratio, 5 um to 1.25 um");
            Assert.Close(4.0, s2 / s3, 0.12, 0, "shortfall ratio, 1.25 um to 0.3125 um");
        }
    }
}
