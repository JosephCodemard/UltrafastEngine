using System;
using UltrafastEngine.Numerics;

namespace UltrafastEngine.Pulses
{
    /// <summary>
    /// The single shared time/frequency coordinate system for one propagation run.
    /// Every PulseField and every PathElement in that run must reference the SAME
    /// FrequencyGrid instance -- pass it explicitly everywhere rather than letting
    /// it be inferred, so a mismatched grid throws immediately (see ArrayOps) instead
    /// of silently producing wrong numbers.
    ///
    /// Convention (matches the widely-used "centered time / centered offset frequency"
    /// convention from the nonlinear-fibre-optics literature):
    ///   - Time is centered on t=0, ascending, N points, spacing DTime.
    ///   - OmegaOffset (capital Omega, "Omega = omega - omega0") is centered on 0,
    ///     ascending, and is the FFT-conjugate axis of Time.
    ///   - OmegaAbsolute = OmegaCenter + OmegaOffset -- same index order as OmegaOffset,
    ///     just shifted by the carrier. This is what you interpolate physical
    ///     (Zemax-derived) dispersion data onto.
    ///   - CarrierIndex is N/2 (OmegaOffset[N/2] == 0), except on a grid whose centre was moved off the carrier to hold a second band
    ///     (CarrierShifted): then it is the carrier's bin.
    /// </summary>
    public sealed class FrequencyGrid
    {
        public int N { get; }
        public double DTime { get; }
        public double[] Time { get; }
        public double OmegaCenter { get; }
        /// <summary>The carrier the user asked for (the grid centre is snapped to the frequency step, so it can differ by up to half a step);
        /// NaN when the grid is not a run grid. Reported dispersion (GD, GDD, TOD of elements) is evaluated here.</summary>
        public double RequestedOmega { get; set; } = double.NaN;
        /// <summary>The frequency at which element dispersion is reported: the requested carrier when it is on this grid, else the centre.</summary>
        public double ReportOmega => CarrierShifted || !double.IsNaN(RequestedOmega) && Math.Abs(RequestedOmega - OmegaCenter) <= FrameReach ? RequestedOmega : OmegaCenter;
        /// <summary>True when the lattice centre was moved off the pulse carrier so that the grid also holds a second spectral band (the second
        /// harmonic of a coating, GridPlanner requiredBands); <see cref="RequestedOmega"/> is then the carrier.</summary>
        public bool CarrierShifted { get; private set; }
        /// <summary>The lattice frequency of the pulse carrier: <see cref="OmegaCenter"/> unless the centre was moved. Envelopes are referred to
        /// <see cref="OmegaCenter"/> (field = Re{A e^{-i OmegaCenter t}}); everything that means "the carrier" uses this.</summary>
        public double CarrierOmega => CarrierShifted ? OmegaAbsolute[CarrierIndex] : OmegaCenter;
        /// <summary>Frequency offsets from <see cref="CarrierOmega"/>: <see cref="OmegaOffset"/> unless the centre was moved.</summary>
        public double[] CarrierOffset
        {
            get
            {
                if (!CarrierShifted) return OmegaOffset;
                if (_carrierOffset == null) { double c = CarrierOmega; var o = new double[N]; for (int i = 0; i < N; i++) o[i] = OmegaAbsolute[i] - c; _carrierOffset = o; }
                return _carrierOffset;
            }
        }
        private double[] _carrierOffset;
        /// <summary>Above this frequency the grid holds a second harmonic band of its own (0: none): stored transverse profiles keep samples on
        /// both sides of it, and a re-planned grid keeps the time step.</summary>
        public double SecondBandFromRad { get; private set; }
        /// <summary>Marks the grid as holding a second band above <paramref name="fromRad"/>; with <paramref name="carrier"/> given, the lattice
        /// centre was moved and <paramref name="carrier"/> is the pulse carrier. Call on a freshly created grid.</summary>
        public FrequencyGrid WithSecondBand(double fromRad, double carrier = double.NaN)
        {
            if (!double.IsNaN(carrier)) { RequestedOmega = carrier; CarrierShifted = true; }
            SecondBandFromRad = fromRad;
            if (fromRad > 0) Transverse.TransverseOps.MarkSecondBand(OmegaAbsolute, fromRad);
            return this;
        }
        /// <summary>The frequency of the co-moving frame (rad/s): linear terms remove the group delay at this frequency, so the window moves
        /// with the pulse carrier, not with the lattice centre (WP P9). Equal to <see cref="ReportOmega"/>.</summary>
        public double FrameOmega => ReportOmega;
        /// <summary>How far the requested carrier may sit from the centre and still be this grid's carrier: one step on the run grid, and on
        /// grids derived from it (finer steps, <see cref="WithFrameOf"/>) the step of the grid it was copied from.</summary>
        private double FrameReach => Math.Max(DOmega, _parentStep);
        private double _parentStep;
        /// <summary>Gives this grid (derived from <paramref name="parent"/> for the same light: a re-planned grid, a tail grid, a cavity
        /// window) the parent's requested carrier, so the frame does not change along one grid lineage. A grid whose centre is further
        /// than a step from that carrier (a new carrier) keeps its own. Returns this grid. It changes the grid in place: call it on a
        /// freshly created grid, before any <see cref="Physics.OmegaAxis"/> is built from it (an axis copies the frame once).</summary>
        public FrequencyGrid WithFrameOf(FrequencyGrid parent)
        {
            if (parent == null || double.IsNaN(parent.RequestedOmega)) return this;
            if (parent.SecondBandFromRad > 0 && OmegaAbsolute[N - 1] > parent.SecondBandFromRad)
                WithSecondBand(parent.SecondBandFromRad);
            if (parent.CarrierShifted && Math.Abs(parent.OmegaCenter - OmegaCenter) <= Math.Max(DOmega, parent.DOmega))
            {
                RequestedOmega = parent.RequestedOmega; CarrierShifted = true;
                _parentStep = Math.Max(parent.DOmega, parent._parentStep);
                return this;
            }
            double reach = Math.Max(Math.Max(DOmega, parent.DOmega), parent._parentStep);
            if (Math.Abs(parent.RequestedOmega - OmegaCenter) > reach) return this;
            RequestedOmega = parent.RequestedOmega;
            _parentStep = Math.Max(parent.DOmega, parent._parentStep);
            return this;
        }
        /// <summary><see cref="WithFrameOf"/> when the parent's centre was moved off its carrier, else this grid unchanged (a lattice-centred helper
        /// grid of an instrument).</summary>
        public FrequencyGrid WithShiftOf(FrequencyGrid parent) => parent != null && parent.CarrierShifted ? WithFrameOf(parent) : this;
        public double[] OmegaOffset { get; }
        /// <summary>Frequency offsets from <see cref="ReportOmega"/> (equal to <see cref="OmegaOffset"/> when the carrier is not snapped).</summary>
        public double[] OmegaOffsetFromReport() { double r = ReportOmega; if (r == OmegaCenter) return OmegaOffset; var o = new double[N]; for (int i = 0; i < N; i++) o[i] = OmegaAbsolute[i] - r; return o; }
        public double[] OmegaAbsolute { get; }
        public double DOmega { get; }
        public int CarrierIndex => CarrierShifted ? N / 2 + (int)Math.Round((RequestedOmega - OmegaCenter) / DOmega) : N / 2;

        private FrequencyGrid(int n, double dTime, double[] time, double omegaCenter,
                               double[] omegaOffset, double[] omegaAbsolute, double dOmega)
        {
            N = n;
            DTime = dTime;
            Time = time;
            OmegaCenter = omegaCenter;
            OmegaOffset = omegaOffset;
            OmegaAbsolute = omegaAbsolute;
            DOmega = dOmega;
        }

        /// <summary>
        /// Build a grid from an explicit sample count, time step, and carrier
        /// angular frequency. N must be a power of two (required by ComplexFft).
        /// </summary>
        public static FrequencyGrid Create(int n, double dTimeSeconds, double omegaCenterRadPerS)
        {
            if (n <= 0 || (n & (n - 1)) != 0)
                throw new ArgumentException("FrequencyGrid requires N to be a power of two (got " + n + ").");
            if (dTimeSeconds <= 0)
                throw new ArgumentException("dTimeSeconds must be positive.");

            var time = new double[n];
            for (int i = 0; i < n; i++) time[i] = (i - n / 2) * dTimeSeconds;

            double dOmega = 2.0 * Math.PI / (n * dTimeSeconds);
            var omegaOffset = new double[n];
            var omegaAbsolute = new double[n];
            for (int i = 0; i < n; i++)
            {
                omegaOffset[i] = (i - n / 2) * dOmega;
                omegaAbsolute[i] = omegaCenterRadPerS + omegaOffset[i];
            }

            return new FrequencyGrid(n, dTimeSeconds, time, omegaCenterRadPerS, omegaOffset, omegaAbsolute, dOmega);
        }

        /// <summary>
        /// Convenience constructor: pick a centre wavelength and a total simulation
        /// time window (should comfortably exceed the pulse duration AND, if any
        /// nonlinear segment uses a delayed Raman response, the Raman decay time --
        /// see Convolution's circular-wraparound caveat).
        /// </summary>
        public static FrequencyGrid FromWavelengthWindow(double lambdaCenterM, double totalTimeWindowS, int n)
        {
            double omega0 = 2.0 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / lambdaCenterM;
            double dt = totalTimeWindowS / n;
            return Create(n, dt, omega0);
        }

        /// <summary>
        /// Wavelength axis for plotting only (never used inside the physics engine).
        /// Returns NaN for grid points at or below zero absolute frequency, which can
        /// occur at the edges of a very wide grid -- those points are not physical
        /// wavelengths and should not be plotted.
        /// </summary>
        public double[] WavelengthAxisM()
        {
            var result = new double[N];
            for (int i = 0; i < N; i++)
                result[i] = OmegaAbsolute[i] > 0
                    ? 2.0 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / OmegaAbsolute[i]
                    : double.NaN;
            return result;
        }
    }
}
