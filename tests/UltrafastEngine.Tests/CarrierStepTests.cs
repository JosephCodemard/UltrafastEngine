// CarrierStepTests.cs -- the adaptive step of carrier-resolved elements: the cap that keeps the ERK4(3)-IP stages sampling the phase
// mismatch of the generated waves (Steppers.MismatchStepCap, Engine/Executor.cs PropagateField), and the self-convergence it restores.
using System;
using System.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Grid, carrier and solver accuracy")]
    public class CarrierStepTests
    {
        [Test(Reference = "definition: pi / max |Im L_j - (omega_j / omega_c) Im L_c| over the bins whose drive is at least the tolerance of the largest", Tolerance = "1e-15")]
        public void MismatchStepCap_IsPiOverTheLargestDrivenMismatch()
        {
            // bins at omega = 1, 2, 3, 4 (carrier at 1, Im L_c = 10: the reference is 10, 20, 30, 40)
            var L = new[] { new Complex(0, 10), new Complex(0, 25), new Complex(0, 1030), new Complex(0, 1e6) };
            var drive = new Complex[] { 1, 1e-3, 0.1, 1e-7 };
            double Omega(int j) => j + 1.0;
            Assert.Close(Math.PI / 1000, Steppers.MismatchStepCap(L, drive, Omega, 0, 1e-6), 1e-15, 0, "the third bin (1030 - 30) decides; the fourth is driven below the tolerance");
            Assert.Close(Math.PI / (1e6 - 40), Steppers.MismatchStepCap(L, drive, Omega, 0, 1e-8), 1e-15, 0, "at a tolerance of 1e-8 the fourth bin is driven");
            Assert.True(double.IsPositiveInfinity(Steppers.MismatchStepCap(new[] { new Complex(0, 10), new Complex(0, 20) }, new Complex[] { 1, 1 }, Omega, 0, 1e-6)), "no mismatch: no cap");
        }

        /// <summary>2 cm of fibre (beta2 -20 ps^2/km, beta3 0.1 ps^3/km, n2 2.6e-20 m^2/W, silica Raman, 50 um^2), a 60 fs sech^2 at 1550 nm,
        /// carrier-resolved with self-steepening, 2048 envelope points in 3 ps.</summary>
        private static RunResult Fibre(JsonObject stepper)
        {
            var el = O("id", "f", "type", "fiber", "lengthM", 0.02, "betasPsKm", new[] { -20.0, 0.1 }, "n2", 2.6e-20, "raman", "silica", "effectiveAreaM2", 50e-12);
            var sys = Systems.SystemDescription.FromJson(O("format", "ultrafast-system", "version", 2, "name", "f", "elements", A(el)));
            var run = O("format", "ultrafast-run", "version", 2, "pulse", O("shape", "sech2", "centerWavelengthM", 1550e-9, "durationFwhmS", 60e-15, "peakPowerW", 20000.0),
                "grid", O("auto", false, "n", 2048, "windowS", 3e-12), "physics", O("fieldMode", "carrier", "selfSteepening", true), "compute", O("backend", "cpu"),
                "stepper", stepper);
            return Simulation.Run(sys, Specs.RunSpec.FromJson(run));
        }

        // Without the cap the step settled where the third harmonic's mismatch (2e5 rad/m) turns by 4 pi per step (7.1e-5 m): the stages at
        // 0, h/2, h saw its drive as constant, the error estimate read 6e-8, and the field ended 2.3e-3 away from the converged one (274 steps,
        // 385 rejected). With it: 2.3e-6 in 1772 steps. The reference is fixed RK4IP with 3200 steps (2.2e-7 from a run at tolerance 1e-12).
        [Test(Reference = "self-convergence: the default tolerance (1e-6) against fixed RK4IP with 3200 steps (2.2e-7 from the tolerance-1e-12 run); the error estimate controls the error (before the cap: 2.3e-3)", Tolerance = "1e-5 (spectral L2)")]
        public void CarrierResolvedFibre_AtTheDefaultTolerance_IsConverged()
        {
            var a = Fibre(O("tolerance", 1e-6)); var b = Fibre(O("method", "rk4ip", "steps", 3200));
            double num = 0, den = 0;
            for (int i = 0; i < a.Output.Ax.Length; i++) { num += (a.Output.Ax[i] - b.Output.Ax[i]).Magnitude * (a.Output.Ax[i] - b.Output.Ax[i]).Magnitude; den += b.Output.Ax[i].Magnitude * b.Output.Ax[i].Magnitude; }
            double rel = Math.Sqrt(num / den);
            var st = a.Records[0].Steps;
            Console.WriteLine($"    error {rel:E2}, {st.Accepted} steps (+{st.Rejected} rejected), largest {st.MaxStepM:E3} m");
            Assert.True(string.Join(" ", a.Records[0].Notes).Contains("carrier-resolved steps of at most"), "the cap is noted");
            Assert.Less(st.MaxStepM, 1.6e-5, "steps sample the third-harmonic mismatch (pi / 2e5 rad/m)");
            Assert.Less(rel, 1e-5, "output spectrum against the converged run, relative L2");
        }
    }
}
