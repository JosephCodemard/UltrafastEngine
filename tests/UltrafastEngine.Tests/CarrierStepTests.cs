// CarrierStepTests.cs -- the adaptive step of carrier-resolved elements: the cap that keeps the ERK4(3)-IP stages sampling the phase
// mismatch of the generated waves that matter at the tolerance (Steppers.MismatchStepCap, Engine/Executor.cs PropagateField), the
// self-convergence it restores, and a bound on the step count of a weakly broadening plate.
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
        [Test(Reference = "definition (Steppers.MismatchStepCap): the largest h whose unsampled entries (D_j h > pi) err by at most (1 + 2/pi) h ||N_unsampled|| <= tolerance ||a||", Tolerance = "1e-15")]
        public void MismatchStepCap_SamplesTheBandsWhoseAliasedDriveExceedsTheTolerance()
        {
            // entries at omega = 1, 2, 3, 4 (carrier at 1, Im L_c = 10, so the waves moving with the carrier's phase have Im L = 10, 20, 30,
            // 40): mismatches D = 0, 5, 1000 and 1e6 - 40. Rates |N| = 1, 1e-3, 0.1 and x; ||a|| = 1, tolerance 1e-6
            var L = new[] { new Complex(0, 10), new Complex(0, 25), new Complex(0, 1030), new Complex(0, 1e6) };
            double Omega(int j) => j + 1.0;
            Complex[] N(double x) => new Complex[] { 1, 1e-3, 0.1, x };
            double bound = 1e-6 / (1 + 2 / Math.PI);
            // x = 1e-7: in a step of pi / 1000 the fourth entry adds at most 3e-10, far below the tolerance: the third decides
            Assert.Close(Math.PI / 1000, Steppers.MismatchStepCap(L, N(1e-7), 1.0, Omega, 0, 1e-6), 1e-15, 0, "a weak far band is not sampled");
            // x = 1e-2: steps longer than pi / D_4 (3.1e-6 m) leave the fourth entry unsampled; it is harmless up to h = bound / x
            Assert.Close(bound / 1e-2, Steppers.MismatchStepCap(L, N(1e-2), 1.0, Omega, 0, 1e-6), 1e-15, 0, "the error bound of the unsampled band sets the step");
            // x = 1: the fourth entry would err by more than the tolerance in any step that does not sample it
            Assert.Close(Math.PI / (1e6 - 40), Steppers.MismatchStepCap(L, N(1), 1.0, Omega, 0, 1e-6), 1e-15, 0, "a strong far band is sampled");
            // the cap scales with the field: the same rates on a field ten times larger allow ten times the error
            Assert.Close(10 * bound / 1e-2, Steppers.MismatchStepCap(L, N(1e-2), 10.0, Omega, 0, 1e-6), 1e-15, 0, "relative to ||a||");
            // entries the operator does not drive (N = 0: the negative-frequency half of a real field) carry no weight
            Assert.Close(Math.PI / 1000, Steppers.MismatchStepCap(L, new Complex[] { 1, 1e-3, 0.1, 0 }, 1.0, Omega, 0, 1e-6), 1e-15, 0, "an undriven entry is ignored");
            Assert.True(double.IsPositiveInfinity(Steppers.MismatchStepCap(new[] { new Complex(0, 10), new Complex(0, 20) }, new Complex[] { 1, 1 }, 1.0, Omega, 0, 1e-6)), "no mismatch: no cap");
        }

        /// <summary>2 cm of fibre (beta2 -20 ps^2/km, beta3 0.1 ps^3/km, n2 2.6e-20 m^2/W, silica Raman, 50 um^2), a 60 fs sech^2 at 1550 nm,
        /// carrier-resolved with self-steepening, 2048 envelope points in 3 ps.</summary>
        private static RunResult Fibre(JsonObject stepper, double peakPowerW = 20000.0, double lengthM = 0.02)
        {
            var el = O("id", "f", "type", "fiber", "lengthM", lengthM, "betasPsKm", new[] { -20.0, 0.1 }, "n2", 2.6e-20, "raman", "silica", "effectiveAreaM2", 50e-12);
            var sys = Systems.SystemDescription.FromJson(O("format", "ultrafast-system", "version", 2, "name", "f", "elements", A(el)));
            var run = O("format", "ultrafast-run", "version", 2, "pulse", O("shape", "sech2", "centerWavelengthM", 1550e-9, "durationFwhmS", 60e-15, "peakPowerW", peakPowerW),
                "grid", O("auto", false, "n", 2048, "windowS", 3e-12), "physics", O("fieldMode", "carrier", "selfSteepening", true), "compute", O("backend", "cpu"),
                "stepper", stepper);
            return Simulation.Run(sys, Specs.RunSpec.FromJson(run));
        }

        // Without the cap the step settled where the third harmonic's mismatch (2e5 rad/m) turns by 4 pi per step (7.1e-5 m): the stages at
        // 0, h/2, h saw its drive as constant, the error estimate read 6e-8, and the field ended 2.3e-3 away from the converged one (274 steps,
        // 385 rejected). With the cap from the entrance field over every bin the drive reached to 1e-6 of its peak: 2.1e-6 in 1772 steps;
        // that criterion re-evaluated along the fibre: 2.2e-7 in 12174 steps. With the bins whose unsampled drive could err by more than
        // the tolerance in a step, read on every step's end state: 4.6e-6 in 1514 steps (+1); at tolerance 1e-7, 1.9e-7: the error follows
        // the tolerance. The reference is fixed RK4IP with 3200 steps (2.2e-7 from a run at tolerance 1e-12).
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
    
        private static double RelL2(RunResult a, RunResult b)
        {
            double num = 0, den = 0;
            for (int i = 0; i < a.Output.Ax.Length; i++) { var d = a.Output.Ax[i] - b.Output.Ax[i]; num += d.Real * d.Real + d.Imaginary * d.Imaginary; den += b.Output.Ax[i].Magnitude * b.Output.Ax[i].Magnitude; }
            return Math.Sqrt(num / den);
        }

        // The cap is re-evaluated along the element (StepperSettings.StateStepCap, every Executor.MismatchCapEvery accepted steps). Here the
        // field broadens 20 times (rms) in 2 cm at 150 kW (soliton order 4.2, fission after about 1.4 cm), and the bands it drives
        // carry larger mismatches as they broaden: the cap falls from 1.2e-5 m at the entrance to 8e-7 m. Measured: read on every step's
        // end state, 4.5e-7 from the reference in 17159 steps (+6); at the start of every 4th step only, 1.1e-5 (a cap that lags the field
        // during fission); from the entrance field alone, 2.1e-3 in 2584 steps (the original failure: 1.9e-3 in 2606 steps). The criterion
        // on the drive alone took 29170 steps for 7.0e-6. The reference is fixed RK4IP with 16000 steps: 1.6e-5 from the run with 8000, so about 1e-6 from the
        // converged field (fourth order).
        [Test(Slow = true, Reference = "self-convergence: the default tolerance (1e-6) against fixed RK4IP with 16000 steps (about 1e-6 from converged) on a fibre whose spectrum broadens 20 times; the cap from the entrance field alone was 1.9e-3 away", Tolerance = "1e-5 (spectral L2)")]
        public void CarrierResolvedFibre_ThatBroadensStrongly_IsConverged()
        {
            const double P = 150000.0;
            var a = Fibre(O("tolerance", 1e-6), P);
            int keep = Engine.Executor.MismatchCapEvery;
            RunResult entrance;
            try { Engine.Executor.MismatchCapEvery = int.MaxValue; entrance = Fibre(O("tolerance", 1e-6), P); } finally { Engine.Executor.MismatchCapEvery = keep; }
            var reference = Fibre(O("method", "rk4ip", "steps", 16000), P);
            double broadening = RmsSpectralWidth(a.Output) / RmsSpectralWidth(a.Input), rel = RelL2(a, reference), relEntrance = RelL2(entrance, reference);
            var st = a.Records[0].Steps; var se = entrance.Records[0].Steps;
            Console.WriteLine($"    broadening {broadening:F1}x; re-evaluated: error {rel:E2}, {st.Accepted} steps (+{st.Rejected}); entrance only: error {relEntrance:E2}, {se.Accepted} steps (+{se.Rejected})");
            Assert.Greater(broadening, 10, "the case broadens strongly (rms spectral width)");
            Assert.True(string.Join(" ", a.Records[0].Notes).Contains("(at the entrance"), "the cap is noted with its entrance value");
            Assert.Greater(st.Accepted, 5 * se.Accepted, "the re-evaluated cap follows the broadened drive (its steps shrink along the fibre)");
            Assert.Less(rel, 1e-5, "output spectrum against the converged run, relative L2");
            Assert.Greater(relEntrance, 1e-4, "the entrance field alone misses the generated bands (the finding this guards)");
        }

        /// <summary>0.5 mm of fused silica (constant 100 um beam), a 20 fs, 3 uJ Gaussian at 800 nm, carrier-resolved with Raman and
        /// self-steepening, 2048 envelope points in 1 ps: B = 0.77 rad, the spectrum broadens weakly.</summary>
        private static RunResult Plate(JsonObject stepper)
        {
            var el = O("id", "p", "type", "bulk", "material", "FusedSilica", "lengthM", 5e-4, "beam", O("kind", "constant", "radiusM", 100e-6));
            var sys = Systems.SystemDescription.FromJson(O("format", "ultrafast-system", "version", 2, "name", "plate", "elements", A(el)));
            var run = O("format", "ultrafast-run", "version", 2, "pulse", O("shape", "gaussian", "centerWavelengthM", 800e-9, "durationFwhmS", 20e-15, "energyJ", 3e-6),
                "grid", O("auto", false, "n", 2048, "windowS", 1e-12), "compute", O("backend", "cpu"),
                "physics", O("fieldMode", "carrier", "selfSteepening", true), "stepper", stepper);
            return Simulation.Run(sys, Specs.RunSpec.FromJson(run));
        }

        // The weakly broadening plate of the GPU parity cases. Its steps sample the third harmonic (D about 1.1e6 rad/m, pi / D = 2.8e-6 m)
        // and the bands it drives in turn once it grows (the fifth); a weak wave far out (the seventh harmonic at 112 nm, D = 5e9 rad/m, at
        // 5e-12 of the field) adds far less than the tolerance in a step and is not sampled. Measured: 1349 steps (+5 rejected by the cap
        // read on the end state of a step), 3.6e-8 from the reference. The criterion on the drive alone (every bin above 1e-6 of its peak,
        // re-evaluated every 4 steps) took 96732 steps for this plate and 491779 with n4; the cap from the entrance field alone took 245 steps
        // and ended 3.0e-5 away (the first step generates the third harmonic, whose own drive the entrance field cannot show). The bound
        // (3 times the measured count) catches a return of either. The reference is fixed RK4IP with 2000 steps, 7e-9 from 4000 steps.
        [Test(Reference = "self-convergence: the default tolerance (1e-6) against fixed RK4IP with 2000 steps (7e-9 from 4000); step count against the measured 1349 (the drive-floor criterion took 96732)", Tolerance = "1e-6 (spectral L2); 4000 steps")]
        public void CarrierResolvedPlate_ThatBroadensWeakly_TakesFewSteps()
        {
            var a = Plate(O("tolerance", 1e-6));
            var reference = Plate(O("method", "rk4ip", "steps", 2000));
            var st = a.Records[0].Steps;
            double rel = RelL2(a, reference);
            Console.WriteLine($"    {st.Accepted} steps (+{st.Rejected}), smallest {st.MinStepM:E3} m, B {a.Records[0].BIntegralRad:F3} rad, error {rel:E2}");
            Assert.Less(st.Accepted, 4000, "steps of a weakly broadening carrier-resolved plate");
            Assert.Less(rel, 1e-6, "output spectrum against the converged run, relative L2 (the entrance cap alone: 3.0e-5)");
        }
    }
}
