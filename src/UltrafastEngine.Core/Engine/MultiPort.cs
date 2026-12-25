// MultiPort.cs -- beams at ports: packets, how packets merge, and the elements with more than one input or output.
//
//   interface IReportsCarrierPhase                                 an active element whose carrier phase is known
//   interface IMultiPortElement : IActiveElement
//     string ContinuingPort                                        the output a Sequential system keeps (`output`)
//   class BeamPacket           PulseField Pulse; PathLedger Path; double EnergyJ
//   class MergeContext         Cw, Warnings, MismatchJ             what a merge needs from its run
//   static class Packets
//     List<BeamPacket> Merge(IEnumerable<BeamPacket> packets, MergeContext ctx)
//     BeamPacket Strongest(IEnumerable<BeamPacket> packets)
//     Complex Overlap(PathLedger a, PathLedger b)                  mode overlap of two tracked Gaussian beams
//   class BeamSplitterElement : IMultiPortElement                  the splitter family: c = t a - r b, d = r a + t b (parametric, real r and t),
//                                                                  or c = t a + r' b, d = r a + t' b with complex coefficients by frequency
//                                                                  (a coating stack: SplitterCoefficients; absorption booked as "coating")
//     (Complex X, Complex Y) Coefficient(inPort, outPort, omega, omegaRef)
//     DispersionPoint PortDispersion(inPort, outPort, omega)        GDD of a path (a pure quadratic phase, or the stack's arg r / arg t, step
//                                                                  CoatingGddStep = 1e-6 omega); Execute checks light from the substrate side
//                                                                  (CheckSubstrateSide: beyond the critical angle an error, a lossy Stokes coating a warning)
//     List<LinearTerm> TransmittedGlass, ReflectedGlass            glass on each path (beamSplitter / polarizingSplitter material)
//     DispersionPoint GlassDispersion(inPort, outPort, grid)        the frame and dispersion that glass takes out, for the path ledger
//   class BeamTiltElement : IActiveElement                         misalignment of an arm
//   class DelayTerm : PhaseTerm                                    a pure delay, phase omega tau
//
// An element runs once per packet per input port. That is exact for a linear element, by superposition: interference
// appears when the packets on one output merge. Merging puts them in a common frame, from their ledgers, and takes the
// overlap of their modes: tracked Gaussians analytically, carried profiles by adding the fields point by point.
// Reference: docs/reference/branches.md.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Pulses;
using UltrafastEngine.Results;

namespace UltrafastEngine.Engine
{
    /// <summary>An active element that adds its carrier phase to <see cref="ActiveContext.Own"/>, or changes none.</summary>
    public interface IReportsCarrierPhase { }

    /// <summary>An active element with several ports. Outputs other than <see cref="ContinuingPort"/> are given as by-products
    /// named after their port; <see cref="ActiveContext.InputPort"/> says which input the pulse is on.</summary>
    public interface IMultiPortElement : IActiveElement
    {
        string ContinuingPort { get; }
    }

    /// <summary>A pulse on an edge, with its history.</summary>
    public sealed class BeamPacket
    {
        public PulseField Pulse;
        public PathLedger Path;
        public double EnergyJ => Pulse.TotalEnergyJ();
    }

    /// <summary>What a merge needs from its run: the source's kind of beam, where warnings go, and where mode mismatch is booked.</summary>
    public sealed class MergeContext
    {
        public bool Cw;
        public ICollection<string> Warnings = new List<string>();
        public double MismatchJ;
    }

    public static class Packets
    {
        /// <summary>The packet with the most energy; null if there are none.</summary>
        public static BeamPacket Strongest(IEnumerable<BeamPacket> packets) => packets.OrderByDescending(p => p.EnergyJ).FirstOrDefault();

        /// <summary>Add up the packets that are mutually coherent and fit one time window. Others stay separate.</summary>
        public static List<BeamPacket> Merge(IEnumerable<BeamPacket> packets, MergeContext ctx)
        {
            var result = new List<BeamPacket>();
            foreach (var p in packets)
            {
                var into = result.FindIndex(q => CanMerge(q, p, ctx.Cw));
                if (into < 0) result.Add(p);
                else result[into] = Sum(result[into], p, ctx);
            }
            return result;
        }

        private static bool CanMerge(BeamPacket a, BeamPacket b, bool cw)
        {
            if (a.Path.SourceId != b.Path.SourceId) return false;
            if (a.Pulse.Profile != null != (b.Pulse.Profile != null)) throw new Models.ModelException("A beam with a carried transverse profile meets one without: give both arms a profile, or neither.");
            var g = a.Pulse.Grid; var h = b.Pulse.Grid;
            if (cw) return g.N == h.N && g.OmegaCenter == h.OmegaCenter;
            double dt = Math.Abs(a.Path.FrameDelayS - b.Path.FrameDelayS);
            return dt / 2 + Math.Max(HalfExtentS(a), HalfExtentS(b)) < 0.5 * Math.Max(g.N * g.DTime, h.N * h.DTime);
        }

        /// <summary>Half-width of the interval around t = 0 that holds all but 1e-6 of the energy.</summary>
        private static double HalfExtentS(BeamPacket p)
        {
            var power = PulseMetrics.TemporalPower(p.Pulse);
            var time = p.Pulse.Grid.Time;
            double total = power.Sum(), outside = 0;
            foreach (int i in Enumerable.Range(0, power.Length).OrderByDescending(k => Math.Abs(time[k])))
            {
                outside += power[i];
                if (outside > 1e-6 * total) return Math.Abs(time[i]);
            }
            return 0;
        }

        private static BeamPacket Sum(BeamPacket a, BeamPacket b, MergeContext ctx)
        {
            if (!a.Path.PhaseKnown || !b.Path.PhaseKnown)
            {
                string w = "Beams meet after an element that does not report its carrier phase: the fringe position is arbitrary, the visibility is right.";
                if (!ctx.Warnings.Contains(w)) ctx.Warnings.Add(w);
            }
            // a different carrier: both go on the grid that spans more (a fundamental and its harmonic in an f-2f interferometer)
            var target = a.Pulse.Grid.N * a.Pulse.Grid.DOmega >= b.Pulse.Grid.N * b.Pulse.Grid.DOmega ? a.Pulse.Grid : b.Pulse.Grid;
            target = Spanning(target, a.Pulse, b.Pulse);
            double tauRef = 0.5 * (a.Path.FrameDelayS + b.Path.FrameDelayS), phiRef = a.Path.PhaseRad;
            var pa = Rebased(a, target, tauRef, phiRef, target.CarrierOmega, ctx);
            var pb = Rebased(b, target, tauRef, phiRef, target.CarrierOmega, ctx);
            var path = a.Path.Clone();
            path.ArrivalS += tauRef - a.Path.FrameDelayS;
            path.FrameDelayS = tauRef; path.PhaseRad = phiRef;
            path.PhaseKnown = a.Path.PhaseKnown && b.Path.PhaseKnown;
            path.Tail = MergeTails(a, b, tauRef, phiRef);
            int n = target.N;
            var ax = new Complex[n]; var ay = new Complex[n];
            if (pa.Profile != null)
            {
                if (pa.Profile.Basis.M != pb.Profile.Basis.M) throw new Models.ModelException("Beams with carried profiles on different grids meet: use the same transverse grid in both arms.");
                var w = target.OmegaAbsolute;
                var ex = Transverse.TransverseOps.Expand(pa.Ax, w, pa.Profile); var ey = Transverse.TransverseOps.ExpandY(pa.Ay, w, pa.Profile);
                var fx = Transverse.TransverseOps.Expand(pb.Ax, w, pb.Profile); var fy = Transverse.TransverseOps.ExpandY(pb.Ay, w, pb.Profile);
                for (int i = 0; i < ex.Length; i++) { ex[i] += fx[i]; ey[i] += fy[i]; }
                var (cx, cy) = Transverse.TransverseOps.CollapseVector(ex, ey, pa.Profile.Basis, w, pa.Profile.Origin, out var prof);
                var q = new PulseField(target, cx, cy, a.Pulse.RepRateHz) { Profile = prof };
                return new BeamPacket { Pulse = q, Path = path };
            }
            var overlap = Overlap(a.Path, b.Path);
            for (int i = 0; i < n; i++) { ax[i] = pa.Ax[i] + overlap * pb.Ax[i]; ay[i] = pa.Ay[i] + overlap * pb.Ay[i]; }
            ctx.MismatchJ += (1 - overlap.Magnitude * overlap.Magnitude) * pb.TotalEnergyJ();
            return new BeamPacket { Pulse = a.Pulse.Grid == target ? a.Pulse.WithSpectrum(ax, ay) : new PulseField(target, ax, ay, a.Pulse.RepRateHz), Path = path };
        }

        /// <summary>Energy fraction of <paramref name="p"/> at frequencies outside the band of <paramref name="g"/> (0 on its own grid).</summary>
        internal static double OutsideBand(PulseField p, FrequencyGrid g)
        {
            if (ReferenceEquals(p.Grid, g)) return 0;
            double lo = g.OmegaCenter - 0.5 * g.N * g.DOmega - 0.5 * g.DOmega, hi = g.OmegaCenter + 0.5 * g.N * g.DOmega - 0.5 * g.DOmega, tot = 0, outside = 0;
            for (int i = 0; i < p.Grid.N; i++)
            {
                double e = p.Ax[i].Magnitude * p.Ax[i].Magnitude + p.Ay[i].Magnitude * p.Ay[i].Magnitude, w = p.Grid.OmegaAbsolute[i];
                tot += e;
                if (w < lo || w >= hi) outside += e;
            }
            return tot > 0 ? outside / tot : 0;
        }

        /// <summary>Energy fraction (of one beam) outside <c>target</c>'s band that still counts as inside it: below any
        /// precision the engine reports (the energy ledger closes to 1e-12).</summary>
        internal const double SpanningLightTolerance = 1e-12;

        /// <summary><paramref name="target"/> if its band holds the light of both beams (their grids' bands may be wider or shifted: a
        /// 5 nm detuning shifts the band by a few bins and used to double N for everything after the merge); else a grid with the
        /// same window, the time step halved until the band spans both grids' bands, centred between them (exactly related to both
        /// when they share the window, as the grids of one run do). Two beams of distant carriers (a 515 nm beam fed beside a 1030 nm
        /// one) otherwise lost the one outside the other's band.</summary>
        internal static FrequencyGrid Spanning(FrequencyGrid target, PulseField a, PulseField b)
        {
            FrequencyGrid g = a.Grid, h = b.Grid;
            double Lo(FrequencyGrid x) => x.OmegaCenter - 0.5 * x.N * x.DOmega;
            double Hi(FrequencyGrid x) => x.OmegaCenter + 0.5 * x.N * x.DOmega;
            double lo = Math.Min(Lo(g), Lo(h)), hi = Math.Max(Hi(g), Hi(h));
            if (Lo(target) <= lo + 0.5 * target.DOmega && Hi(target) >= hi - 0.5 * target.DOmega) return target;
            // the light-aware keep is exact only when the grids share window and time step and their carriers sit on the same bin lattice
            // (as the grids of one run do); otherwise the resampler interpolates or shifts in time and the 1e-12 bound does not hold
            bool lattice = true;
            foreach (var x in new[] { g, h })
            {
                double m = (x.OmegaCenter - target.OmegaCenter) / target.DOmega;
                lattice &= Math.Abs(x.N * x.DTime - target.N * target.DTime) < 1e-9 * target.N * target.DTime && Math.Abs(x.DTime - target.DTime) < 1e-9 * target.DTime && Math.Abs(m - Math.Round(m)) < 1e-6;
            }
            if (lattice && OutsideBand(a, target) <= SpanningLightTolerance && OutsideBand(b, target) <= SpanningLightTolerance) return target;
            int k = 0;
            while (target.N * Math.Pow(2, k) * target.DOmega < hi - lo && k < 8) k++;
            return GridResampler.Derive(target, 0, -k, 0.5 * (lo + hi));
        }

        private static TailLedger MergeTails(BeamPacket a, BeamPacket b, double tauRef, double phiRef)
        {
            if (a.Path.Tail == null || b.Path.Tail == null) return a.Path.Tail ?? b.Path.Tail;
            double dA = a.Path.FrameDelayS - tauRef, pA = a.Path.PhaseRad - phiRef, dB = b.Path.FrameDelayS - tauRef, pB = b.Path.PhaseRad - phiRef;
            var t = a.Path.Tail.Clone();
            t.Multiply(w => Complex.FromPolarCoordinates(1, pA + (w - a.Pulse.Grid.CarrierOmega) * dA));
            var u = b.Path.Tail.Clone();
            u.Multiply(w => Complex.FromPolarCoordinates(1, pB + (w - b.Pulse.Grid.CarrierOmega) * dB));
            t.Add(u);
            return t;
        }

        /// <summary>The spectrum on <paramref name="target"/>, in the frame of delay tauRef and phase phiRef at the target's carrier.</summary>
        private static PulseField Rebased(BeamPacket p, FrequencyGrid target, double tauRef, double phiRef, double omegaRef, MergeContext ctx)
        {
            var g = p.Pulse.Grid; int n = g.N;
            var ax = new Complex[n]; var ay = new Complex[n];
            for (int i = 0; i < n; i++)
            {
                double w = g.OmegaAbsolute[i];
                var f = Complex.FromPolarCoordinates(1, p.Path.PhaseRad + (w - g.CarrierOmega) * p.Path.FrameDelayS - phiRef - (w - omegaRef) * tauRef);
                ax[i] = p.Pulse.Ax[i] * f; ay[i] = p.Pulse.Ay[i] * f;
            }
            var q = p.Pulse.WithSpectrum(ax, ay);
            q.Profile = p.Pulse.Profile;
            if (ReferenceEquals(g, target)) return q;
            var r = GridResampler.Resample(q, target, out double lost);
            r.Profile = p.Pulse.Profile;
            if (lost > 1e-3)
            {
                string w = string.Format(CultureInfo.InvariantCulture, "{0:P2} of a beam's energy is outside the grid two beams meet on.", lost);
                if (!ctx.Warnings.Contains(w)) ctx.Warnings.Add(w);
            }
            return r;
        }

        /// <summary>Amplitude overlap of two tracked Gaussian beams at one plane, with their tilts and offsets: the integral of u1* u2
        /// over x and y for unit-normalised u. 1 for identical beams; no tracked beams means perfect alignment is assumed.</summary>
        public static Complex Overlap(PathLedger a, PathLedger b)
        {
            if (a.Beam == null || b.Beam == null)
            {
                if (a.TiltXRad != b.TiltXRad || a.TiltYRad != b.TiltYRad || a.OffsetXM != b.OffsetXM || a.OffsetYM != b.OffsetYM)
                    throw new Models.ModelException("Beams with a tilt or offset meet, but there is no tracked beam to work out their overlap: give the run an inputBeam.");
                return Complex.One;
            }
            double k = a.Beam.K0;
            return Axis(a.Beam.Qx, b.Beam.Qx, k, b.TiltXRad - a.TiltXRad, b.OffsetXM - a.OffsetXM) * Axis(a.Beam.Qy, b.Beam.Qy, k, b.TiltYRad - a.TiltYRad, b.OffsetYM - a.OffsetYM);
        }

        /// <summary>One plane. With E = Re{A exp(-i w t)}, u = exp(-a x^2), a = -(k / 2)(Im + i Re)(1 / q).</summary>
        private static Complex Axis(Complex q1, Complex q2, double k, double tilt, double offset)
        {
            Complex Width(Complex q) { var iq = 1 / q; return -(k / 2) * new Complex(iq.Imaginary, iq.Real); }
            var a1 = Width(q1); var a2 = Width(q2);
            var A = Complex.Conjugate(a1) + a2;
            var B = 2 * a2 * offset + Complex.ImaginaryOne * k * tilt;
            return Complex.Sqrt(2 * Math.Sqrt(a1.Real * a2.Real) / A) * Complex.Exp(B * B / (4 * A) - a2 * offset * offset);
        }
    }

    /// <summary>The complex amplitude coefficients of a splitter at one frequency, power-normalised (|r|^2 = R, |t|^2 = T) and already in the lab
    /// x / y frame: r and t for light arriving on port a (the incident medium's side), r' (<c>R2</c>) and t' (<c>T2</c>) for light arriving on port b
    /// (the substrate's side). A lossless stack has |r|^2 + |t|^2 = 1, t' = t and r' = -r* t / t* (Stokes relations).</summary>
    public struct SplitterCoefficients
    {
        public Complex Rx, Ry, Tx, Ty, R2x, R2y, T2x, T2y;
        /// <summary>Not null when light from the substrate side cannot be described at this frequency (a stack with n_medium sin(aoi) &gt;= n_substrate: no
        /// propagating angle in the substrate): the error raised when that side is lit (<see cref="BeamSplitterElement.Coefficient"/>).</summary>
        public string FromSubstrateError;
        /// <summary>max over s and p of |1 - |r|^2 - |t|^2| of a coating that is not a stack (its r', t' come from the Stokes relations, exact only when this
        /// is 0); NaN for a stack (r', t' from the reversed stack, exact).</summary>
        public double StokesDefect;
    }

    /// <summary>The splitter family: a 2x2 element with r and t by frequency and polarisation. Parametric (the first constructor): lossless,
    /// c = t a - r b, d = r a + t b (Stokes relations, r' = -r) with real r and t (and an optional pure phase). Complex (the second, a coating
    /// stack): c = t a + r' b, d = r a + t' b with the coefficients of <see cref="SplitterCoefficients"/>; what a lossy stack absorbs is booked as
    /// "coating". Types differ only in their coefficients and port names (Compiler.CompileSplitter). <c>side</c> = -1 reverses the sign of r
    /// (parametric) or swaps the two faces (complex): the same plate met from its other face.</summary>
    public sealed class BeamSplitterElement : IMultiPortElement, IReportsCarrierPhase
    {
        private readonly Func<double, (double Rx, double Ry)> _reflect;
        private readonly Func<double, double, double> _phaseR, _phaseT;
        private readonly Func<double, SplitterCoefficients> _complex;
        private readonly System.Collections.Concurrent.ConcurrentDictionary<double, SplitterCoefficients> _memo = new System.Collections.Concurrent.ConcurrentDictionary<double, SplitterCoefficients>();
        private readonly double _side;
        private readonly string _a, _b, _c, _d;
        private readonly VirtualInput _virtual;

        public BeamSplitterElement(string kind, Func<double, (double Rx, double Ry)> reflect, Func<double, double, double> phaseR, Func<double, double, double> phaseT, double side,
            string a, string b, string c, string d, string continuingPort, VirtualInput virtualOnB)
        {
            Kind = kind; _reflect = reflect; _phaseR = phaseR; _phaseT = phaseT; _side = side;
            _a = a; _b = b; _c = c; _d = d; ContinuingPort = continuingPort; _virtual = virtualOnB;
        }

        /// <summary>A splitter with complex, frequency-dependent coefficients (a coating stack): <paramref name="coefficients"/> gives r, t, r', t' in the
        /// x / y frame at an absolute frequency (rad/s). The full complex coefficient acts on the field (its carrier phase and delay included, so two
        /// beams that meet later interfere with the coating's phases); <see cref="PortDispersion"/> reports its GDD.</summary>
        public BeamSplitterElement(string kind, Func<double, SplitterCoefficients> coefficients, double side, string a, string b, string c, string d, string continuingPort, VirtualInput virtualOnB)
        {
            Kind = kind; _complex = coefficients ?? throw new ArgumentNullException(nameof(coefficients)); _side = side;
            _a = a; _b = b; _c = c; _d = d; ContinuingPort = continuingPort; _virtual = virtualOnB;
        }

        /// <summary>True: complex coefficients (a coating stack); false: the parametric splitter.</summary>
        public bool IsComplex => _complex != null;

        /// <summary>The complex coefficients at <paramref name="omega"/> (memoised per frequency; a run evaluates the same grid on every packet).
        /// There is no light at omega &lt;= 0 (the envelope's grid can reach it), and a material has no index there: all coefficients are zero.</summary>
        public SplitterCoefficients Coefficients(double omega) => omega > 0 ? _memo.GetOrAdd(omega, _complex) : new SplitterCoefficients { StokesDefect = double.NaN };

        /// <summary>Glass on the transmitted (a -> c, b -> d) and reflected (a -> d, b -> c) paths, applied after the 2x2 split as the
        /// terms of a plate would be (co-moving frame). Empty: no glass, and the element runs exactly as without it.</summary>
        public List<LinearTerm> TransmittedGlass { get; } = new List<LinearTerm>();
        public List<LinearTerm> ReflectedGlass { get; } = new List<LinearTerm>();
        public bool HasGlass => TransmittedGlass.Count > 0 || ReflectedGlass.Count > 0;
        /// <summary>The input a Sequential system's pulse arrives on (a, or "in" for a leakMirror).</summary>
        public string MainInput => _a;

        /// <summary>The glass terms on the path from <paramref name="inPort"/> to <paramref name="outPort"/>.</summary>
        public List<LinearTerm> GlassOn(string inPort, string outPort)
        {
            bool onB = string.Equals(inPort, _b, StringComparison.OrdinalIgnoreCase), toC = string.Equals(outPort, _c, StringComparison.OrdinalIgnoreCase);
            return onB == toC ? ReflectedGlass : TransmittedGlass;
        }

        /// <summary>Dispersion, carrier phase and group delay the glass of one path takes out of the field on grid <paramref name="g"/>
        /// (the sum of the terms as <see cref="Executor"/> reports them; zero without glass). A Branched system adds it to the path
        /// ledger of each output, as it would after a plate.</summary>
        public DispersionPoint GlassDispersion(string inPort, string outPort, FrequencyGrid g)
        {
            var own = new DispersionPoint();
            foreach (var t in GlassOn(inPort, outPort)) { var d = Executor.Reported(t, g); if (!double.IsNaN(d.GroupDelayS)) own += d; }
            return own;
        }

        private PulseField ThroughGlass(PulseField p, string inPort, string outPort, ElementRecord rec, ref DispersionPoint own)
        {
            var terms = GlassOn(inPort, outPort);
            if (terms.Count == 0) return p;
            var axis = OmegaAxis.FromGrid(p.Grid);
            foreach (var t in terms) p = Executor.ApplyTerm(p, t, axis, rec, ref own);
            return p;
        }

        /// <summary>A fed beam's glass ran in its own grid's frame (<paramref name="own"/>); put it in the main beam's (<paramref name="main"/>,
        /// about <paramref name="omega0"/>) so the two add coherently: times exp(i (phi_v + tau_v (w - w_v)) - i (phi_m + tau_m (w - w0))).</summary>
        private static PulseField Reframe(PulseField v, DispersionPoint own, DispersionPoint main, double omega0)
        {
            if (own.FramePhaseRad == main.FramePhaseRad && own.FrameDelayS == main.FrameDelayS && v.Grid.CarrierOmega == omega0) return v;
            int n = v.Grid.N; double wv = v.Grid.CarrierOmega;
            var ax = new Complex[n]; var ay = new Complex[n];
            for (int i = 0; i < n; i++)
            {
                double w = v.Grid.OmegaAbsolute[i];
                var f = Complex.FromPolarCoordinates(1, (own.FramePhaseRad - main.FramePhaseRad) + own.FrameDelayS * (w - wv) - main.FrameDelayS * (w - omega0));
                ax[i] = v.Ax[i] * f; ay[i] = v.Ay[i] * f;
            }
            return v.WithSpectrum(ax, ay);
        }

        public string Kind { get; }
        public string Description => Kind;
        public double OutputOmega0 => double.NaN;
        public bool TransverseAware => true;
        public string ContinuingPort { get; }

        /// <summary>Amplitude from an input to an output at one frequency, for x and y.</summary>
        public (Complex X, Complex Y) Coefficient(string inPort, string outPort, double omega, double omegaRef)
        {
            bool onB = string.Equals(inPort, _b, StringComparison.OrdinalIgnoreCase), toC = string.Equals(outPort, _c, StringComparison.OrdinalIgnoreCase);
            if (_complex != null)
            {
                if (!(omega > 0)) return (Complex.Zero, Complex.Zero);
                var k = Coefficients(omega);
                bool refl = onB == toC;                 // a -> d and b -> c are the reflections
                bool fromSubstrate = onB != (_side < 0); // side 2: the plate met from its other face
                if (fromSubstrate && k.FromSubstrateError != null) return (Complex.Zero, Complex.Zero);   // no propagating angle: Execute raises the error where light is
                if (refl) return fromSubstrate ? (k.R2x, k.R2y) : (k.Rx, k.Ry);
                return fromSubstrate ? (k.T2x, k.T2y) : (k.Tx, k.Ty);
            }
            var (rx, ry) = _reflect(omega);
            bool reflected = onB == toC;   // a -> d and b -> c are the reflections
            double sign = !reflected ? 1 : (onB ? -_side : _side);
            double phase = (reflected ? _phaseR : _phaseT)?.Invoke(omega, omegaRef) ?? 0;
            Complex X = (reflected ? Math.Sqrt(rx) : Math.Sqrt(1 - rx)) * sign, Y = (reflected ? Math.Sqrt(ry) : Math.Sqrt(1 - ry)) * sign;
            if (phase == 0) return (X, Y);
            var f = Complex.FromPolarCoordinates(1, phase);
            return (X * f, Y * f);
        }

        /// <summary>Relative frequency step of the second difference that gives a coating's GDD (<see cref="PortDispersion"/>, a chirped mirror's
        /// BounceCoating): 1e-6, so a feature 1e-3 of the carrier frequency wide is resolved to about 1e-5 (round-off: about 1e-4 fs^2 at 1 um).</summary>
        public const double CoatingGddStep = 1e-6;

        /// <summary>GDD a path from <paramref name="inPort"/> to <paramref name="outPort"/> picks up (the leakMirror's gddFs2 /
        /// leakGddFs2: a pure quadratic phase, so GDD only; a coating stack: the GDD of its complex coefficient, x or y as
        /// <paramref name="xComponent"/> says, else the stronger), for the reported own / system dispersion.</summary>
        public Physics.DispersionPoint PortDispersion(string inPort, string outPort, double omega, bool? xComponent = null)
        {
            if (_complex != null)
            {
                // the stack's GDD on this path at omega: second difference of the phase of the pulse's main component (xComponent), else of the stronger
                // coefficient (x or y). Step CoatingGddStep omega: a stack can have features (a thick layer's fringes, a chirped mirror's ripple) far
                // narrower than 1e-3 omega, which a coarser step would average away; the phase is exact to round-off, so the error is ~1e-4 fs^2
                double hw = CoatingGddStep * omega;
                var (x0, y0) = Coefficient(inPort, outPort, omega, omega);
                bool useX = xComponent ?? x0.Magnitude >= y0.Magnitude;
                if (useX && x0 == Complex.Zero) useX = false; else if (!useX && y0 == Complex.Zero) useX = true;
                Complex At(double w) { var (x, y) = Coefficient(inPort, outPort, w, omega); return useX ? x : y; }
                var lo = At(omega - hw); var mid = At(omega); var hi = At(omega + hw);
                if (lo == Complex.Zero || mid == Complex.Zero || hi == Complex.Zero) return new Physics.DispersionPoint();
                return new Physics.DispersionPoint { GddS2 = ((hi / mid).Phase - (mid / lo).Phase) / (hw * hw) };
            }
            bool onB = string.Equals(inPort, _b, StringComparison.OrdinalIgnoreCase), toC = string.Equals(outPort, _c, StringComparison.OrdinalIgnoreCase);
            var f = onB == toC ? _phaseR : _phaseT;
            if (f == null) return new Physics.DispersionPoint();
            double h = 1e-3 * omega;
            return new Physics.DispersionPoint { GddS2 = (f(omega + h, omega) - 2 * f(omega, omega) + f(omega - h, omega)) / (h * h) };
        }

        private PulseField Through(PulseField p, string inPort, string outPort)
        {
            int n = p.Grid.N;
            var ax = new Complex[n]; var ay = new Complex[n];
            for (int i = 0; i < n; i++)
            {
                if (p.Ax[i] == Complex.Zero && p.Ay[i] == Complex.Zero) continue;
                var (x, y) = Coefficient(inPort, outPort, p.Grid.OmegaAbsolute[i], p.Grid.CarrierOmega);
                ax[i] = p.Ax[i] * x; ay[i] = p.Ay[i] * y;
            }
            var q = p.WithSpectrum(ax, ay);
            q.Profile = p.Profile;
            return q;
        }

        public PulseField Execute(ActiveContext ctx, PulseField p)
        {
            string port = ctx.InputPort ?? _a;
            if (_complex != null) CheckSubstrateSide(ctx, p, string.Equals(port, _b, StringComparison.OrdinalIgnoreCase) != (_side < 0), port);
            var c = Through(p, port, _c); var d = Through(p, port, _d);
            // a lossy stack: what does not leave through c or d is absorbed in the coating
            if (_complex != null)
            {
                double ein = p.TotalEnergyJ(), absorbed = ein - c.TotalEnergyJ() - d.TotalEnergyJ();
                Executor.AddLoss(ctx.Record, "coating", absorbed);
                const string note = "coating: the absorption is booked for each input beam on its own; two coherent beams on both inputs also interfere inside an absorbing coating, and that part is not booked (the energy closure shows it)";
                if ((ctx.InGraph || _virtual != null) && absorbed > 1e-9 * ein && !ctx.Record.Notes.Contains(note)) ctx.Record.Notes.Add(note);
            }
            DispersionPoint glassC = new DispersionPoint(), glassD = new DispersionPoint();
            if (HasGlass) { c = ThroughGlass(c, port, _c, ctx.Record, ref glassC); d = ThroughGlass(d, port, _d, ctx.Record, ref glassD); }
            if (_virtual != null && !ctx.InGraph)
            {
                // the fed beam is built on a grid around its own carrier (as in a Branched system), passed through the splitter at its
                // own frequencies, and only then brought onto the run's grid; what falls outside that grid is booked and reported
                var vg = Executor.VirtualInputGrid(p.Grid, _virtual.Spec);
                var v = _virtual.Spec.Build(vg, 0, ctx.Result.Warnings);
                var f = Complex.FromPolarCoordinates(1, _virtual.PhaseRad);
                v = v.WithSpectrum(v.Ax.Select(z => z * f).ToArray(), v.Ay.Select(z => z * f).ToArray());
                ctx.Record.EnergyInJ += v.TotalEnergyJ();
                if (_complex != null) CheckSubstrateSide(ctx, v, !(_side < 0), _b);
                var vc = Through(v, _b, _c); var vd = Through(v, _b, _d);
                if (_complex != null) Executor.AddLoss(ctx.Record, "coating", v.TotalEnergyJ() - vc.TotalEnergyJ() - vd.TotalEnergyJ());
                if (HasGlass)
                {
                    DispersionPoint vgc = new DispersionPoint(), vgd = new DispersionPoint();
                    vc = Reframe(ThroughGlass(vc, _b, _c, ctx.Record, ref vgc), vgc, glassC, p.Grid.CarrierOmega);
                    vd = Reframe(ThroughGlass(vd, _b, _d, ctx.Record, ref vgd), vgd, glassD, p.Grid.CarrierOmega);
                }
                if (!ReferenceEquals(vg, p.Grid))
                {
                    double before = vc.TotalEnergyJ() + vd.TotalEnergyJ();
                    vc = GridResampler.Resample(vc, p.Grid, out _); vd = GridResampler.Resample(vd, p.Grid, out _);
                    double lostJ = before - vc.TotalEnergyJ() - vd.TotalEnergyJ();
                    Executor.AddLoss(ctx.Record, "fed beam outside the run's grid", lostJ);
                    if (before > 0 && lostJ > 1e-3 * before)
                        ctx.Result.Warnings.Add(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                            "Element '" + ctx.Element.Id + "': fed beam at {0:G5} nm: {1:P1} of its energy at the splitter outputs lies outside the run's frequency grid (use a Branched system, or widen the grid)",
                            2e9 * Math.PI * Numerics.PhysicalConstants.SpeedOfLightMPerS / vg.OmegaCenter, lostJ / before));
                }
                c = Added(c, vc); d = Added(d, vd);
            }
            bool keepC = string.Equals(ContinuingPort, _c, StringComparison.OrdinalIgnoreCase);
            var other = keepC ? d : c;
            string otherPort = keepC ? _d : _c;
            ctx.Byproduct(otherPort, other);
            bool? mainX = null;
            if (_complex != null) { double ex = 0, ey = 0; for (int i = 0; i < p.Grid.N; i++) { ex += p.Ax[i].Magnitude * p.Ax[i].Magnitude; ey += p.Ay[i].Magnitude * p.Ay[i].Magnitude; } mainX = ex >= ey; }
            // at the reported carrier (FrameOmega), as Executor.Reported gives a linear term's GDD
            ctx.Own += PortDispersion(port, ContinuingPort, p.Grid.FrameOmega, mainX);
            // the glass frame of the continuing port; a Branched system adds each output's own to its path ledger (GraphExecutor)
            if (HasGlass && !ctx.InGraph) ctx.Own += keepC ? glassC : glassD;
            if (!ctx.InGraph) Executor.AddLoss(ctx.Record, "port " + otherPort + " (not tracked)", other.TotalEnergyJ());
            return keepC ? c : d;
        }

        /// <summary>Largest |1 - |r|^2 - |t|^2| above which the Stokes relations (r' = -r* t / t*, t' = t) of a coating that is not a stack are reported as approximate.</summary>
        public const double StokesTolerance = 1e-9;
        /// <summary>Spectral power share of the peak below which a bin counts as dark for the substrate-side checks.</summary>
        public const double LitShare = 1e-6;

        /// <summary>Light on the substrate side (bins above <see cref="LitShare"/> of the peak): a stack beyond the critical angle there is an error (the
        /// message of <see cref="SplitterCoefficients.FromSubstrateError"/> at the strongest such bin); a coating that is not a stack has r', t' from the
        /// Stokes relations, exact for a lossless coating only: a warning (once per element) when |1 - |r|^2 - |t|^2| exceeds <see cref="StokesTolerance"/>.</summary>
        private void CheckSubstrateSide(ActiveContext ctx, PulseField p, bool fromSubstrate, string port)
        {
            if (!fromSubstrate) return;
            double worst = 0, atW = double.NaN, pk = 0, tirPw = 0; string tir = null;
            for (int i = 0; i < p.Grid.N; i++) pk = Math.Max(pk, p.Ax[i].Magnitude * p.Ax[i].Magnitude + p.Ay[i].Magnitude * p.Ay[i].Magnitude);
            for (int i = 0; i < p.Grid.N; i++)
            {
                double w = p.Grid.OmegaAbsolute[i], pw = p.Ax[i].Magnitude * p.Ax[i].Magnitude + p.Ay[i].Magnitude * p.Ay[i].Magnitude;
                if (!(w > 0) || pw <= LitShare * pk) continue;
                var k = Coefficients(w);
                if (k.FromSubstrateError != null && pw > tirPw) { tirPw = pw; tir = k.FromSubstrateError; }
                if (k.StokesDefect > worst) { worst = k.StokesDefect; atW = w; }
            }
            // light from the substrate where it has no propagating angle (a stack, n_medium sin(aoi) >= n_substrate): an error at the strongest such bin;
            // bins with less than LitShare of the peak pass as zero
            if (tir != null) throw new Models.ModelException(tir);
            if (!(worst > StokesTolerance) || ctx?.Result == null) return;
            string msg = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "Element '{0}': light arrives on port {1} (the substrate side), and the coating is not a stack, so its r' and t' come from the Stokes relations (r' = -r* t / t*, t' = t), which hold for a lossless coating only; "
                + "this coating has |r|^2 + |t|^2 = 1 - {2:G3} at {3:G5} nm (the worst lit frequency), so the substrate-side outputs are approximate. Give the coating as a stack (layers with n and k: the substrate side is then the reversed stack, exact) or make R + T = 1.",
                ctx.Element?.Id, port, worst, 2e9 * Math.PI * Numerics.PhysicalConstants.SpeedOfLightMPerS / atW);
            if (!ctx.Result.Warnings.Contains(msg)) ctx.Result.Warnings.Add(msg);
        }

        private static PulseField Added(PulseField p, PulseField v)
        {
            int n = p.Grid.N;
            var ax = new Complex[n]; var ay = new Complex[n];
            for (int i = 0; i < n; i++) { ax[i] = p.Ax[i] + v.Ax[i]; ay[i] = p.Ay[i] + v.Ay[i]; }
            var q = p.WithSpectrum(ax, ay);
            q.Profile = p.Profile;
            return q;
        }
    }

    /// <summary>A beam tilted or offset against the axis. A carried profile takes the tilt as a phase (offsets need a grid move, so
    /// they go in the ledger only, for mode overlap); the path ledger keeps both.</summary>
    public sealed class BeamTiltElement : IActiveElement, IReportsCarrierPhase
    {
        private readonly double _tx, _ty, _ox, _oy;
        public BeamTiltElement(double tiltXRad, double tiltYRad, double offsetXM, double offsetYM) { _tx = tiltXRad; _ty = tiltYRad; _ox = offsetXM; _oy = offsetYM; }
        public string Kind => "beamTilt";
        public string Description => "tilt and offset of the beam";
        public double OutputOmega0 => double.NaN;
        public bool TransverseAware => true;

        public PulseField Execute(ActiveContext ctx, PulseField p)
        {
            if (ctx.Path != null) { ctx.Path.TiltXRad += _tx; ctx.Path.TiltYRad += _ty; ctx.Path.OffsetXM += _ox; ctx.Path.OffsetYM += _oy; }
            if (p.Profile == null) return p;
            if (!(p.Profile.Basis is Transverse.CartesianBasis b)) { ctx.Result.Warnings.Add("Element '" + ctx.Element.Id + "': a tilt of a carried profile needs a cartesian grid."); return p; }
            if (_ox != 0 || _oy != 0) ctx.Result.Warnings.Add("Element '" + ctx.Element.Id + "': an offset is not applied to a carried profile.");
            var prof = p.Profile.Clone();
            int nf = prof.Omega.Length;
            for (int f = 0; f < nf; f++)
            {
                double k = prof.Omega[f] / Numerics.PhysicalConstants.SpeedOfLightMPerS;
                for (int m = 0; m < b.M; m++) prof.Data[m * nf + f] *= Complex.FromPolarCoordinates(1, k * (_tx * b.X[m] + _ty * b.Y[m]));
            }
            var q = p.WithSpectrum(p.Ax, p.Ay); q.Profile = prof;
            return q;
        }
    }

    /// <summary>A pure delay: phase omega tau, with no dispersion. In the co-moving frame it changes only the ledger.</summary>
    public sealed class DelayTerm : PhaseTerm
    {
        public double DelayS { get; }
        public DelayTerm(double delayS) { DelayS = delayS; }
        public override string Description => string.Format(CultureInfo.InvariantCulture, "delay {0:G6} fs", DelayS * 1e15);
        public override double GroupDelayAt(double omega) => DelayS;
        protected override void Phase(double[] omega, double[] phi) { for (int i = 0; i < omega.Length; i++) phi[i] = omega[i] * DelayS; }
    }
}
