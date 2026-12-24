// RateEquationDevice.cs -- rate-equation gain on a device (WP G5): the fibre rate equations with forward and backward ASE (W3) and the
// inversion, ASE and saturation updates of a pumped gain crystal, packed as jobs that a device back-end may take.
//
// How it works. A CPU routine with a device form packs its inputs into a RateJob and calls RateEquationDevices.Run(job):
//   FiberRateEquations: one Gauss-Seidel sweep (FiberSweepJob: every slice solved for its N2 by the same Illinois regula falsi), and
//                       the march of every channel at frozen N2, batched over perturbed inversions for Newton's Jacobian (FiberMarchJob);
//   GainCrystal:        a cw pumping interval with the spectrally resolved inter-pulse ASE of AseModel (CrystalPumpJob), the decay with
//                       ASE (CrystalPumpJob, Mode 1), one energy-model pass with Frantz-Nodvik saturation (CrystalPassJob) and the full-model
//                       pass with the field, ASE seed and SPM (CrystalFullPassJob, Pass1D and PassSpatial).
// The run's compute back-end (ComputeBackends.Current, or each device back-end of "auto") may implement IRateEquationBackend: it returns
// null when it did the job (outputs written into the job), or the reason why not (the cpu back-end, no device, no double precision, a
// small problem under auto, all device slots busy, not enough memory, a device error). Any reason leaves the job's inputs untouched and
// the CPU code runs as before, so the result does not depend on the device; the device result equals it to rounding (the same algorithm;
// only the order of the sums over channels differs, which can move a stopping test by an iteration). The kernels exist in double precision only: under
// compute.precision "mixed" or "single" a device with FP64 runs them in double and says so; an FP32-only device (the Apple GPU, Metal)
// does not take them. The convergence tests, Newton's linear solve and line search, the pulse-train iteration and the random numbers of
// the ASE seed stay on the host.
//
// Notes. Begin() (thread-static) starts the tally of one element; Note() gives the line the element adds to its record: where the jobs
// ran, how many, and why any ran on the CPU. Nothing is tallied with the cpu back-end.
//
// Classes: RateJob (FiberRateTable, FiberSweepJob, FiberMarchJob, CrystalRateTable, CrystalPumpJob, CrystalPassJob, CrystalFullPassJob),
//          IRateEquationBackend (TryRateJob), RateEquationDevices (Run, Begin, Note, DeviceCalls, CpuCalls, LastReason)
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Transverse;
using System.Threading;

namespace UltrafastEngine.Numerics
{
    /// <summary>A unit of rate-equation work a device may take. <see cref="Work"/> is its size for the "auto" threshold
    /// (channel-slice steps, compared with compute.gpuMinPoints); <see cref="DeviceBytes"/> the device memory it needs.</summary>
    public abstract class RateJob
    {
        public abstract long Work { get; }
        public abstract long DeviceBytes { get; }
        /// <summary>Set by the back-end that ran the job: "opencl #0 (device name)".</summary>
        public string Device;
    }

    /// <summary>The channels of a fibre rate-equation problem (FiberRateEquations): 8 values per channel k at [8 k ..]:
    /// direction (+1 / -1), overlap, sigma_a (m^2), sigma_e (m^2), background loss (1/m), input flux (1/s), ASE bin width (Hz; 0: no source), polarisations.</summary>
    public sealed class FiberRateTable
    {
        public const int Stride = 8;
        public int K, S;
        public double Dz, AreaM2, Nt, TauS;
        public double[] Channels;
    }

    /// <summary>One sweep of FiberRateEquations (forward: slices 0..S-1, else S-1..0): each slice solved for its N2 at the entry fluxes, the
    /// fluxes of the channels travelling the sweep's way carried to the next slice. N2 [S] and Q [K (S + 1)] are read and written.</summary>
    public sealed class FiberSweepJob : RateJob
    {
        public FiberRateTable T;
        public bool Forward;
        public double[] N2, Q;
        /// <summary>Output: the largest |N2_new - N2_old| / N_t of the sweep.</summary>
        public double Change;
        public override long Work => (long)T.K * T.S;
        public override long DeviceBytes => 8L * (T.Channels.Length + T.S + Q.Length + 4);
    }

    /// <summary>Every channel stepped through the fibre at frozen N2, for <see cref="Batch"/> inversion profiles N2 [Batch S]: the pump and
    /// stimulated-emission rates per ion R, W [Batch S] (1/s) from the slice-averaged fluxes; with Batch 1 and Q non-null also the fluxes Q [K (S + 1)].</summary>
    public sealed class FiberMarchJob : RateJob
    {
        public FiberRateTable T;
        public int Batch = 1;
        public double[] N2, R, W, Q;
        public override long Work => (long)T.K * T.S * Batch;
        public override long DeviceBytes => 8L * (T.Channels.Length + 3L * Batch * T.S + (long)T.K * (T.S + 1));
    }

    /// <summary>A pumped gain crystal (GainCrystal) and its inter-pulse ASE (AseModel): Nz slices x Cells transverse cells, index k = j Cells + c.</summary>
    public sealed class CrystalRateTable
    {
        public int Nz, Cells;
        public double Dz, TauS;
        public double[] Nt, CellArea;
        /// <summary>Pump: kind "cw" data (shape per cell in 1/m^2, cross sections, photon energy, power, passes 1 or 2).</summary>
        public double[] PumpShape;
        public double PumpSigmaA, PumpSigmaE, PumpPhotonJ, PumpPowerW;
        public int PumpPasses = 1;
        /// <summary>ASE (null: none): 4 values per frequency i at [4 i ..]: h nu (J), etendue q (1/m^2), sigma_e, sigma_a; bin width (Hz), polarisations.</summary>
        public double[] Ase;
        public double AseBinHz;
        public int AsePolarizations = 2;
        public int AsePoints => Ase == null ? 0 : Ase.Length / 4;
    }

    /// <summary>Mode 0: cw pumping for DurationS in Steps steps (GainCrystal.PumpCw), the absorbed pump energy per (slice, cell) accumulated into
    /// Absorbed when Tally. Mode 1: decay with ASE for DurationS (GainCrystal.Decay). N2 [Nz Cells] is read and written.</summary>
    public sealed class CrystalPumpJob : RateJob
    {
        public CrystalRateTable T;
        public int Mode;
        public double DurationS;
        public int Steps;
        public bool Tally;
        public double[] N2, Absorbed;
        public override long Work => (long)T.Nz * T.Cells * (1 + 2 * T.AsePoints);
        public override long DeviceBytes => 8L * (7L * T.Nz * T.Cells + 2L * T.Cells + 4L * T.AsePoints + 2L * T.AsePoints * T.Nz * T.Cells + 4);
    }

    /// <summary>One energy-model pass through cell <see cref="Cell"/> (GainCrystal.FastPass): per slice the Frantz-Nodvik-scaled spectral gain of the
    /// bins and the matching depletion. E [bins] and N2 are read and written; Gained is the energy gained.</summary>
    public sealed class CrystalPassJob : RateJob
    {
        public CrystalRateTable T;
        public int Cell;
        public double AreaM2, Hbar;
        public bool Reverse;
        public double[] E, SigmaE, SigmaA, Omega, N2;
        public double Gained;
        public override long Work => (long)T.Nz * E.Length;
        public override long DeviceBytes => 8L * (2L * T.Nz * T.Cells + 7L * E.Length + 4);
    }

    /// <summary>One full-model pass of a gain crystal (GainCrystal.Pass1D, or PassSpatial when <see cref="Basis"/> is set): per slice the half linear
    /// steps, the time-ordered Frantz-Nodvik gain of the arrival groups, the ASE seed (1-D) and the self-phase modulation. Spectra are in the engine's
    /// centred order; the back-end writes the outputs only when the whole pass succeeded.</summary>
    public sealed class CrystalFullPassJob : RateJob
    {
        public CrystalRateTable T;
        public int Cells, Nz, Samples;
        public bool Reverse;
        public double Hbar, DTime;
        public double[] SigmaE, SigmaA, OmegaAbs, N2;
        /// <summary>1-D: the field spectra (Ay null when the pulse has one polarisation), the half-step phase factor per bin, the arrival groups (null: all at once).</summary>
        public Complex[] Ax, Ay, Half;
        public int[][] Groups;
        public bool Dispersive;
        /// <summary>Self-phase modulation: n2 (0: none), k0 n2 (rad / (W m)) over the mode area (1-D) or k0 (1/m; spatial), the sub-step length in slices (0: B reported only).</summary>
        public double N2Kerr, Kerr, CarrierK;
        public int SpmEvery;
        /// <summary>1-D: the power shape P(t) / E at the start (null without n2), the spectral energy sum at the start.</summary>
        public double[] SPrev;
        public double EnergyNow, PassWeight;
        /// <summary>1-D ASE: the unit noise sqrt(-ln u1) e^{2 pi i u2} of one slice per bin (the crystal's random sequence); null without ASE.</summary>
        public Func<Complex[]> Noise;
        /// <summary>Spatial: the field [m n + i] in k space, the half step on it, the basis, the profiles, and the arrival groups found from the field in space at the first slice.</summary>
        public Complex[] Ek, HalfStepK;
        public ITransverseBasis Basis;
        public double[] CellArea;
        public Func<double, double[]> IndexChange, Absorption, N2Scale;
        public Func<Complex[], int[][]> ArrivalOf;
        /// <summary>Outputs.</summary>
        public double BIntegral, Photons, EnergyGained, AseSeedJ;
        public override long Work => (long)Samples * Cells;
        public override long DeviceBytes => Basis == null ? 8L * 24 * Samples : 8L * (14L * Samples * Cells + (Basis is RadialBasis ? (long)Cells * Cells : 0) + 6L * Samples + 8L * Nz * Cells);
    }

    /// <summary>A device back-end that runs rate-equation jobs.</summary>
    public interface IRateEquationBackend : IDeviceBackend
    {
        /// <summary>Run the job on a device: null when done (outputs written, <see cref="RateJob.Device"/> set), else why not (job untouched).</summary>
        string TryRateJob(RateJob job);
    }

    public static class RateEquationDevices
    {
        private static long _device, _cpu;
        [ThreadStatic] private static string _lastReason;
        [ThreadStatic] private static Tally _tally;

        private sealed class Tally { public int Device, Cpu; public string Where; public readonly List<string> Reasons = new List<string>(); }

        /// <summary>Jobs run on a device and handed back to the CPU (after a device back-end was asked) since start-up (tests, tools).</summary>
        public static long DeviceCalls => Interlocked.Read(ref _device);
        public static long CpuCalls => Interlocked.Read(ref _cpu);
        /// <summary>Why the calling thread's last job ran on the CPU (null when it ran on a device).</summary>
        public static string LastReason => _lastReason;

        /// <summary>Start the tally of the calling thread's element (see <see cref="Note"/>).</summary>
        public static void Begin() => _tally = new Tally();

        /// <summary>The line an element adds to its notes about where its rate-equation jobs ran since <see cref="Begin"/>; null when no device
        /// back-end was asked (the cpu back-end). Ends the tally.</summary>
        public static string Note()
        {
            var t = _tally; _tally = null;
            if (t == null || t.Device + t.Cpu == 0) return null;
            string s;
            if (t.Device > 0)
            {
                s = "rate equations on the device: " + t.Device + " job(s) on " + t.Where;
                if (ComputeSettingsReduced) s += ", in double precision (the rate-equation kernels exist in double only; compute.precision \"" + ComputeBackends.Settings.Precision + "\" applies to the propagation)";
                if (t.Cpu > 0) s += "; " + t.Cpu + " on the CPU (" + string.Join("; ", t.Reasons) + ")";
            }
            else s = "rate equations on the CPU: " + string.Join("; ", t.Reasons);
            return s;
        }

        private static bool ComputeSettingsReduced => ComputeBackends.Settings.Reduced;

        /// <summary>Run the job on the run's device back-end if it takes it: null when it did, else the reason (the caller then runs the CPU code).</summary>
        public static string Run(RateJob job)
        {
            var cur = ComputeBackends.Current;
            if (cur is CpuBackend || cur is Fp32EmulatedBackend) { _lastReason = "the " + cur.Name + " back-end is in use"; return _lastReason; }
            string why = null, where = null;
            if (cur is IRateEquationBackend one) { why = one.TryRateJob(job); if (why == null) where = cur.Name; }
            else if (cur is AutoBackend)
            {
                foreach (var b in AutoBackend.Candidates().OfType<IRateEquationBackend>())
                {
                    var w = b.TryRateJob(job);
                    if (w == null) { why = null; where = b.Name; break; }
                    why = (why == null ? "" : why + "; ") + b.Name + ": " + w;
                }
                if (where == null && why == null) why = "no device back-end";
            }
            else why = "the " + cur.Name + " back-end has no rate-equation kernels";
            var t = _tally;
            if (why == null)
            {
                Interlocked.Increment(ref _device); _lastReason = null;
                if (t != null) { t.Device++; t.Where = job.Device ?? where; }
                return null;
            }
            Interlocked.Increment(ref _cpu); _lastReason = why;
            if (t != null) { t.Cpu++; if (!t.Reasons.Contains(why) && t.Reasons.Count < 4) t.Reasons.Add(why); }
            return why;
        }
    }
}
