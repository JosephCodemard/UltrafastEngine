// BatchTransform.cs -- batched row transforms for instrument read-outs (FROG, d-scan, cross-correlator), on the device when there is one.
//
// A read-out such as a FROG trace is many independent 1-D transforms of equal length (one per delay or scan step): a batched 2-D
// transform along the rows. BatchTransforms.TimeToFreqRows / FreqToTimeRows do them in the engine's centred convention
// (SpectralTransform: same sign, same normalisation, same shifts), so a caller replaces a loop of SpectralTransform calls by one call.
//
// Where it runs: the run's compute back-end (ComputeBackends.Current, or each device back-end of "auto") may implement
// IBatchTransformBackend. It returns null when it did the transform, or the reason why not (no device, small problem,
// all device slots busy, not enough free memory, length not supported, device error). Any reason sends the call to the CPU
// (the managed or native FFT provider, row by row, exactly as SpectralTransform), so the output does not depend on the device;
// the device result equals it to rounding (~1e-12). Nothing is written to the instrument's output: counters and LastReason
// tell tests and tools where a call ran.
//
// Classes: IBatchTransformBackend (TryRowFft), BatchTransforms (TimeToFreqRows, FreqToTimeRows, RowFft, DeviceCalls, CpuCalls, LastReason)
using System;
using System.Linq;
using System.Numerics;
using System.Threading;

namespace UltrafastEngine.Numerics
{
    /// <summary>A device back-end that can run many equal-length transforms in one batch.</summary>
    public interface IBatchTransformBackend : IDeviceBackend
    {
        /// <summary>Transform the <paramref name="rows"/> consecutive rows of <paramref name="data"/> (length <paramref name="n"/> each, raw DFT
        /// order) in place, exponent sign -1 or +1, optional 1/n. Returns null when done; else why the device did not run it (data untouched).</summary>
        string TryRowFft(Complex[] data, int rows, int n, int exponentSign, bool normalize);
    }

    public static class BatchTransforms
    {
        private static long _device, _cpu;
        [ThreadStatic] private static string _lastReason;

        /// <summary>Batched calls run on a device and on the CPU since start-up (tests, tools).</summary>
        public static long DeviceCalls => Interlocked.Read(ref _device);
        public static long CpuCalls => Interlocked.Read(ref _cpu);
        /// <summary>Why the calling thread's last call ran on the CPU (null when it ran on a device or no device was asked for).</summary>
        public static string LastReason => _lastReason;

        /// <summary>Largest number of samples a caller should hand over in one call (about 64 MB of complex doubles).</summary>
        public const int MaxSamplesPerCall = 1 << 22;

        /// <summary>Rows a caller may batch for transforms of length <paramref name="n"/>.</summary>
        public static int RowsPerCall(int n) => Math.Max(1, MaxSamplesPerCall / Math.Max(1, n));

        /// <summary>Time to frequency, centred convention, for every row of length <paramref name="n"/>: as <see cref="SpectralTransform.TimeToFreq"/> per row.</summary>
        public static void TimeToFreqRows(Complex[] data, int rows, int n) => Centred(data, rows, n, +1, false);

        /// <summary>Frequency to time, centred convention, for every row: as <see cref="SpectralTransform.FreqToTime"/> per row.</summary>
        public static void FreqToTimeRows(Complex[] data, int rows, int n) => Centred(data, rows, n, -1, true);

        private static void Centred(Complex[] data, int rows, int n, int sign, bool normalize)
        {
            if (data.Length < (long)rows * n) throw new ArgumentException("batched transform: the array holds fewer than rows x n samples");
            var row = new Complex[n];
            for (int r = 0; r < rows; r++) { Array.Copy(data, (long)r * n, row, 0, n); ArrayShift.SwapHalvesInPlace(row); Array.Copy(row, 0, data, (long)r * n, n); }
            RowFft(data, rows, n, sign, normalize);
            for (int r = 0; r < rows; r++) { Array.Copy(data, (long)r * n, row, 0, n); ArrayShift.SwapHalvesInPlace(row); Array.Copy(row, 0, data, (long)r * n, n); }
        }

        /// <summary>Raw DFT (no shifts) of every row, in place: on the device when the run's back-end offers one and takes the job, else on the CPU.</summary>
        public static void RowFft(Complex[] data, int rows, int n, int exponentSign, bool normalize)
        {
            _lastReason = null;
            string why = Device(data, rows, n, exponentSign, normalize);
            if (why == null) { Interlocked.Increment(ref _device); return; }
            _lastReason = why;
            Interlocked.Increment(ref _cpu);
            if (rows == 1 && data.Length == n) { Fft.Provider.TransformInPlace(data, exponentSign, normalize); return; }
            var row = new Complex[n];
            for (int r = 0; r < rows; r++)
            {
                Array.Copy(data, (long)r * n, row, 0, n);
                Fft.Provider.TransformInPlace(row, exponentSign, normalize);
                Array.Copy(row, 0, data, (long)r * n, n);
            }
        }

        /// <summary>Null when a device did it; else the reason (the CPU back-end gives "the cpu back-end is in use").</summary>
        private static string Device(Complex[] data, int rows, int n, int sign, bool normalize)
        {
            var cur = ComputeBackends.Current;
            if (cur is CpuBackend || cur is Fp32EmulatedBackend) return "the " + cur.Name + " back-end is in use";
            string why = null;
            if (cur is IBatchTransformBackend one) return one.TryRowFft(data, rows, n, sign, normalize);
            if (cur is AutoBackend)
            {
                foreach (var b in AutoBackend.Candidates().OfType<IBatchTransformBackend>())
                {
                    var w = b.TryRowFft(data, rows, n, sign, normalize);
                    if (w == null) return null;
                    why = (why == null ? "" : why + "; ") + b.Name + ": " + w;
                }
                return why ?? "no device back-end";
            }
            return "the " + cur.Name + " back-end has no batched transforms";
        }
    }
}
