// VectorPlasmaTests.cs -- the built-in plasma in the vector (x, y) carrier-resolved model (Physics/Nonlinear.cs, FieldProblem.NonlinearVector):
// ionisation follows |E|^2 = Ex^2 + Ey^2, the Drude current and the ionisation loss act along E, one density serves both components.
// Gates: linear x equals the scalar model; isotropy under a rotation; circular light against a direct integration of the rate;
// energy per electron (Ip + drift); refused combinations name the cause.
using System;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Materials;
using UltrafastEngine.Physics;
using UltrafastEngine.Pulses;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Photo-ionisation and plasma")]
    public class VectorPlasmaTests
    {
        private const double Qe = 1.602176634e-19, Me = 9.1093837015e-31, Eps0 = 8.8541878128e-12, Cc = 2.99792458e8, IpAr = 15.760, Area = 1e-7, Len = 2e-5;

        /// <summary>Argon (1 bar, no Kerr) in a 20 um cell, ADK (quasi-static in carrier mode), 2 um, 30 fs, no avalanche or recombination.</summary>
        private static RunResult Cell(JsonValue polarization, double energyJ, bool absorption = true, double tauC = 1e-3)
        {
            var o = O("format", "ultrafast-system", "version", 2, "name", "cell", "materials", O("gas", O("gas", O("species", "Ar", "pressureBar", 1.0), "n2", 0.0)));
            o.Set("elements", A(O("id", "cell", "type", "bulk", "material", "gas", "lengthM", Len, "beam", O("kind", "constant", "areaM2", Area),
                "ionization", O("model", "adk", "avalanche", false, "recombinationTimeS", 1e30, "collisionTimeS", tauC, "skipNegligible", false, "absorption", absorption))));
            var run = O("format", "ultrafast-run", "version", 2, "physics", O("selfSteepening", false, "fieldMode", "carrier", "fieldHarmonic", 12), "stepper", O("tolerance", 1e-10));
            var pulse = O("shape", "gaussian", "centerWavelengthM", 2e-6, "durationFwhmS", 30e-15, "energyJ", energyJ);
            pulse.Set("polarization", polarization);
            run.Set("pulse", pulse);
            return Simulation.Run(SystemDescription.FromJson(o), Specs.RunSpec.FromJson(run));
        }

        private static double GasN(string species, double w0) { var nn = new double[1]; new GasIndex(species, 1.0, 293.15).Evaluate(new[] { w0 }, nn); return nn[0]; }
        private static double Frac(RunResult r) => r.Records[0].Values["peakIonizationFraction"];
        private static JsonValue Linear(double deg) => O("angleDeg", deg, "ellipticity", 0.0);
        private static double Loss(RunResult r) => r.Input.TotalEnergyJ() - r.Output.TotalEnergyJ();

        /// <summary>Largest difference of two spectra over the largest amplitude of the reference.</summary>
        private static double Diff(Complex[] a, Complex[] b, Complex[] reference) => a.Select((v, i) => (v - b[i]).Magnitude).Max() / reference.Select(v => v.Magnitude).Max();

        [Test(Reference = "limit: a pulse linearly polarised along x in the vector model is the scalar carrier-resolved model (the same field and density equations)", Tolerance = "field 1e-9, density 1e-12 relative")]
        public void LinearAlongX_VectorEqualsScalar()
        {
            var sc = Cell("x", 3.2e-3);
            var ve = Cell(new JsonArray(new JsonValue[] { 1.0, 0.0, 1e-30, 0.0 }), 3.2e-3);   // a y component of 1e-30: the vector form runs, y stays 0
            Assert.True(ve.Records[0].Notes.Any(n => n.Contains("vector")), "the vector form ran: " + string.Join(" | ", ve.Records[0].Notes));
            Assert.Greater(Frac(sc), 1e-6, "the pulse ionises");
            Assert.Close(Frac(sc), Frac(ve), 1e-12, 0, "ionised fraction");
            Assert.Less(Diff(ve.Output.Ax, sc.Output.Ax, sc.Output.Ax), 1e-9, "output field x");
            Assert.Less(ve.Output.Ay.Select(v => v.Magnitude).Max() / sc.Output.Ax.Select(v => v.Magnitude).Max(), 1e-20, "y stays empty");
        }

        [Test(Reference = "isotropy: the plasma depends on |E|^2 only, so a linear polarisation rotated by 37 degrees ionises like x and gives the rotated field", Tolerance = "field 1e-9, density 1e-9, absorbed energy 1e-9")]
        public void RotatedLinearPolarisation_IsIsotropic()
        {
            var sc = Cell("x", 3.2e-3); var ro = Cell(Linear(37), 3.2e-3);
            double c = Math.Cos(37 * Math.PI / 180), s = Math.Sin(37 * Math.PI / 180);
            Assert.True(ro.Records[0].Notes.Any(n => n.Contains("vector")), "the vector form ran");
            Assert.Close(Frac(sc), Frac(ro), 1e-9, 0, "ionised fraction");
            Assert.Close(Loss(sc), Loss(ro), 1e-9, 0, "absorbed energy");
            var xs = sc.Output.Ax.Select(v => v * c).ToArray(); var ys = sc.Output.Ax.Select(v => v * s).ToArray();
            Assert.Less(Diff(ro.Output.Ax, xs, sc.Output.Ax), 1e-9, "x = cos(37 deg) scalar field");
            Assert.Less(Diff(ro.Output.Ay, ys, sc.Output.Ax), 1e-9, "y = sin(37 deg) scalar field");
        }

        [Test(Reference = "circular light has a constant |E|: the quasi-static ADK rate (Ammosov, Delone & Krainov 1986) integrated directly gives f = 1 - exp(-int W(|E(t)|) dt), |E|^2 = P(t) / (A n0 c eps0)", Tolerance = "ionised fraction 1e-3")]
        public void CircularLight_IonisesAtTheConstantFieldMagnitude()
        {
            var r = Cell("rcp", 6e-3);
            var ar = new AdkRate(IpAr, 1, 1);
            double n0 = GasN("Ar", r.Input.Grid.ReportOmega);
            var pw = PulseMetrics.TemporalPower(r.Input); double dt = r.Input.Grid.DTime, s = 0;
            foreach (double p in pw) s += ar.StaticRate(Math.Sqrt(p / Area / (n0 * Cc * Eps0))) * dt;
            double expected = 1 - Math.Exp(-s);
            Assert.Greater(expected, 1e-6, "the circular pulse ionises (the test can tell the rate)");
            Assert.Close(expected, Frac(r), 1e-3, 0, "ionised fraction of circular light");
            // the same pulse linear ionises very differently (crest field sqrt(2) larger): the test tells |E| from the cycle mean
            Assert.Greater(Frac(Cell("x", 6e-3)) / Frac(r), 10, "linear light of the same energy ionises far more");
        }

        [Test(Reference = "energy per electron: Ip plus the drift energy e^2 |E|^2 / (2 m w^2) of a free electron born at rest in circular light (|E| constant, every birth phase equal); the loss books both", Tolerance = "drift 3 %, Ip 1 %")]
        public void CircularLight_BooksIpAndTheDriftEnergyPerElectron()
        {
            var full = Cell("rcp", 3e-3); var drift = Cell("rcp", 3e-3, absorption: false);   // ionised fraction 1.4e-5: the loss is booked linearly in the density (the Ip booking is 0.4 % low at 0.3 % ionised and 2 % low at 1 %, in the scalar model too)
            double w0 = full.Input.Grid.ReportOmega, n0 = GasN("Ar", w0);
            var ar = new AdkRate(IpAr, 1, 1); var pw = PulseMetrics.TemporalPower(full.Input);
            double dt = full.Input.Grid.DTime, ion = 0, num = 0;
            foreach (double p in pw)
            {
                double e = Math.Sqrt(p / Area / (n0 * Cc * Eps0)), dn = ar.StaticRate(e) * dt * (1 - ion);
                num += dn * Qe * Qe * e * e / (2 * Me * w0 * w0); ion += dn;
            }
            double driftEv = num / ion / Qe, rho = full.Records[0].Values["peakElectronDensityM3"];
            double PerEv(RunResult x) => Loss(x) / (x.Records[0].Values["peakElectronDensityM3"] * Area * Len) / Qe;
            Assert.Greater(driftEv, 20, "a drift energy that dominates");
            Assert.Close(driftEv, PerEv(drift), 0.03, 0, "drift energy per electron (eV), circular light");
            Assert.Close(IpAr, PerEv(full) - PerEv(drift), 0.01, 0, "ionisation energy per electron (eV)");
            Assert.Close(Loss(full), full.Records[0].LossJ["absorption"], 1e-6, 0, "the absorption record closes the energy");
        }

        [Test(Reference = "refusal: a response that is scalar in the vector model (here an expression time response) with a plasma names the response and the fix", Tolerance = "exact")]
        public void UnsupportedResponses_AreRefusedWithTheCauseAndTheFix()
        {
            string Run(bool cubic, JsonValue pol)
            {
                var mat = O("gas", O("species", "Ar", "pressureBar", 1.0), "n2", 0.0);
                if (cubic) { mat = FlatMaterial(2e-20); mat.Set("kerrAnisotropy", -1.2); }
                var ion = cubic ? O("model", "mpi", "sigmaK", 1e-90, "photons", 6, "bandGapEv", 9.0, "neutralDensityM3", 2e28, "avalanche", false, "skipNegligible", false) : O("model", "adk", "avalanche", false, "skipNegligible", false);
                var el = O("id", "cell", "type", "bulk", "material", "X", "lengthM", 1e-5, "beam", O("kind", "constant", "areaM2", Area),
                    "ionization", ion, "timeResponse", O("kind", "expression", "expr", "1e-25*I"));
                var j = O("format", "ultrafast-system", "version", 2, "name", "t");
                j.Set("materials", O("X", mat)); j.Set("elements", A(el));
                var pulse = O("shape", "gaussian", "centerWavelengthM", 800e-9, "durationFwhmS", 100e-15, "energyJ", 1e-6, "polarization", pol);
                try { var r = Go(SystemDescription.FromJson(j), Spec(pulse, O("physics", O("fieldMode", "carrier"), "grid", O("snapCarrier", true)))); return string.Join(" | ", r.Compiled.Warnings); }
                catch (Exception ex) { return "ERROR " + ex.Message; }
            }
            var err = Run(true, "x");
            Assert.True(err.StartsWith("ERROR") && err.Contains("Kerr and Raman responses only") && err.Contains("plasma") && err.Contains("fieldMode") && err.Contains("kerrAnisotropy"), "cubic + plasma + expression: " + err);
            var warn = Run(false, "rcp");
            Assert.True(warn.Contains("scalar (x)") && warn.Contains("scalar in this mode") && warn.Contains("linear polarisation along x"), "elliptical light, plasma + expression: " + warn);
        }
    }
}
