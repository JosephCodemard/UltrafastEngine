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
        // 385 rejected). With the cap from the entrance field: 2.3e-6 in 1772 steps; re-evaluated along the fibre (the weak fifth-harmonic
        // drive is lit once the third harmonic grows): 2.2e-7, the reference's own distance from converged, in 12174 steps. The reference is fixed RK4IP with 3200 steps (2.2e-7 from a run at tolerance 1e-12).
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
        // (the broadened third harmonic and, once it is lit, the fifth) carry mismatches up to 6e6 rad/m: the cap falls from 1.13e-5 m at
        // the entrance to 5.1e-7 m. Measured: re-evaluated, 7.0e-6 from the reference in 29170 steps; from the entrance field alone,
        // 1.9e-3 in 2606 steps (the original failure, further along the fibre). The reference is fixed RK4IP with 16000 steps: 1.6e-5 from
        // the run with 8000, so about 1e-6 from the converged field (fourth order).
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

        [Test(Reference = "definition: a medium without a cubic term (chi(2) only, n2 = 0) drives e^2 only, so the cap sees no third-harmonic band", Tolerance = "exact")]
        public void Chi2OnlyMedium_DrivesNoCubicBand()
        {
            var m = new NonlinearMedium { N2 = 0 };
            Assert.True(!Engine.Executor.CubicDrive(m), "n2 = 0 and no other response: no cubic drive");
            m.N2 = 2.6e-20;
            Assert.True(Engine.Executor.CubicDrive(m), "n2 > 0: cubic drive");
            // a single tone at bin 8 of 64: e^2 has lines at 0 and 16 only, e^3 at 8 and 24
            int nf = 64; var state = new Complex[nf]; state[nf / 2 + 8] = 1; state[nf / 2 - 8] = 1;
            var d2 = Engine.Executor.EntranceDrive(state, nf, false, false, true);
            var d3 = Engine.Executor.EntranceDrive(state, nf, false, true, false);
            Assert.True(d2[nf / 2 + 24].Magnitude < 1e-12 && d2[nf / 2 + 16].Magnitude > 0.4, "chi(2) only: the second harmonic, no third");
            Assert.True(d3[nf / 2 + 24].Magnitude > 0.2, "cubic: the third harmonic");
        }
    }
}
