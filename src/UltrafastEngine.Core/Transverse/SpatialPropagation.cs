using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using UltrafastEngine.Engine;
using UltrafastEngine.Materials;
using UltrafastEngine.Models;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Pulses;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Transverse
{
    /// <summary>
    /// Scalar spatio-temporal envelope propagation, state E(k_perp, omega) (layout [m * n + i], sqrt(W/m^2)):
    /// dE/dz = [L_1D(omega) + i (k_z(omega, k_perp) - k(omega))] E + N(E), with k_z = sqrt(k^2 - k_perp^2)
    /// (non-paraxial, evanescent modes decay) or the paraxial k - k_perp^2 / 2k. L_1D is the element's
    /// frame-referenced 1-D linear operator (dispersion, losses), so diffraction, space-time focusing and
    /// dispersion are all exact in the interaction picture. N is the Kerr + Raman (+ user Delta n) response
    /// evaluated pointwise in (x, t), with self-steepening. Vector fields carry the isotropic chi(3) tensor and, for a cubic
    /// crystal (<see cref="NonlinearMedium.HasCubicAnisotropy"/>), the anisotropic delta_ijkl term that generates the
    /// cross-polarised wave (XPW), with the same arithmetic as the 1-D <see cref="Physics.EnvelopeProblem"/>.
    /// </summary>
    public sealed class SpatialEnvelopeProblem : IPropagationProblem, IStaticRate, Physics.ISampledSignals
    {
        public Models.SignalSet SampledSignals => _signals;
        /// <summary>Phase / attenuation rate (1/m) of the position-dependent terms where the beam is (step control; not part of the B-integral).</summary>
        public double StaticPhaseRate { get; private set; }
        private readonly FrequencyGrid _g;
        private readonly ITransverseBasis _b;
        private readonly NonlinearMedium _m;
        private readonly Complex[] _ramanKernelFreq, _ramanAnisoFreq;
        private readonly double _k0, _tArrival0, _tauElement;
        private readonly string _id;
        /// <summary>The signals the extra responses read, callback signals sampled once in the constructor, before the parallel loops; null when none.</summary>
        private readonly Models.SignalSet _signals;
        private readonly SpatialProperties _props;
        private readonly double[] _dnStatic, _alphaStatic, _n2Static; // per point, when independent of z
        private readonly double[] _omegaOverC;
        public int Length { get; }
        public double LengthM { get; }
        public Complex[] LinearRate { get; }
        public bool Active { get; }

        /// <summary>Vector (Jones) propagation: state = [Ex; Ey], each M x n, with the isotropic chi(3) vector coupling
        /// evaluated pointwise -- nonlinear ellipse rotation and XPM are resolved across the beam.</summary>
        public bool Vector { get; }
        private readonly int _block;
        private readonly double[] _uppe;   // UPPE nonlinear coupling factor n(w) w / (c k_z) per (mode, frequency), or null
        private readonly bool _long;       // longitudinal field E_z in the Kerr term and projection on the transverse plane of each plane wave (cartesian, uppe, electronic Kerr)
        private readonly double[] _kzGrid; // k_z per (mode, frequency), 0 for an evanescent mode or omega <= 0 (longitudinal only)
        private readonly double[] _kGrid;  // k = n(w) w / c per bin (longitudinal only)
        private readonly int[] _nonPositive;   // grid bins at omega <= 0: the drive is kept off them (WP fix-8a, as EnvelopeProblem since WP P11)

        // n2Spectrum: q(omega) per bin (the chi(3) group is evaluated from q E and its rate multiplied by q); with terms outside that group, two
        // problems whose rates add (as EnvelopeProblem)
        private readonly double[] _kerrQ;
        private readonly SpatialEnvelopeProblem _chi3, _rest;
        private bool _kerrQChecked;

        public SpatialEnvelopeProblem(FrequencyGrid grid, ITransverseBasis basis, NonlinearMedium medium, double lengthM, double[] ph1D, double[] amp1D,
            Func<double, double> indexAt, bool paraxial, double tArrivalAtStart, double elementCarrierGroupDelay, string elementId, SpatialProperties props = null,
            bool vector = false, double[] ph1DY = null, double[] amp1DY = null, bool uppe = false, bool longitudinal = false)
        {
            if (longitudinal)
            {
                CheckLongitudinal(basis, medium, props, uppe, elementId);
                vector = true;   // an x input generates y through k_y in the projection
            }
            _long = longitudinal;
            if (!vector && medium != null && medium.IsActive && medium.HasCubicAnisotropy)
                throw new InvalidOperationException("A cubic-anisotropic Kerr medium needs vector (x, y) propagation on the transverse grid: the orthogonal wave (XPW) would be lost.");
            if (vector && Materials.RotationalRamanResponse.Unwrap(medium?.Rotational) is Materials.RotationalRamanResponse vibr && vibr.VibrationalLineCount > 0)
                throw new InvalidOperationException("Element '" + elementId + "': the vibrational (Q-branch) Raman response of a gas is scalar: it is not defined for two polarisation components. Use a linearly polarised pulse (transverse.polarization \"scalar\") or switch it off (vibrationalRaman: false).");
            if (medium?.SpectralWeight != null)
                throw new InvalidOperationException("a spectral weight of the nonlinear rate (a coating Kerr path) is defined for the 1-D envelope problem only, not on a transverse grid");
            if (medium != null && medium.HasKerrSpectrum && (uppe || longitudinal || medium.HasCubicAnisotropy))
                throw new InvalidOperationException("Element '" + elementId + "': n2Spectrum on a transverse grid takes the envelope equation only: transverse.equation \"uppe\", transverse.longitudinal and a cubic Kerr anisotropy are not available with it. Remove that key or n2Spectrum.");
            if (medium != null && medium.HasKerrSpectrum)
            {
                if (medium.HasUnweightedTerms)
                {
                    var scaleOnly = props?.N2Scale == null ? null : new SpatialProperties { N2Scale = props.N2Scale };
                    _chi3 = new SpatialEnvelopeProblem(grid, basis, medium.WeightedGroup(), lengthM, ph1D, amp1D, indexAt, paraxial, tArrivalAtStart, elementCarrierGroupDelay, elementId, scaleOnly, vector, ph1DY, amp1DY);
                    _rest = new SpatialEnvelopeProblem(grid, basis, medium.UnweightedGroup(), lengthM, ph1D, amp1D, indexAt, paraxial, tArrivalAtStart, elementCarrierGroupDelay, elementId, props, vector, ph1DY, amp1DY);
                }
                else _kerrQ = medium.KerrSpectrumWeights(grid.OmegaAbsolute);
            }
            Vector = vector;
            _props = props != null && props.Any ? props : null;
            _g = grid; _b = basis; _m = medium; LengthM = lengthM; _id = elementId;
            _tArrival0 = tArrivalAtStart; _tauElement = elementCarrierGroupDelay;
            _signals = Models.SignalSet.ForResponses(medium?.ExtraResponses, grid.Time, _tArrival0, _tArrival0 + _tauElement);
            _k0 = grid.ReportOmega / PhysicalConstants.SpeedOfLightMPerS;
            int n = grid.N, M = basis.M;
            _block = M * n;
            Length = vector ? 2 * M * n : M * n;
            var lx = BuildLinearRate(grid, basis, lengthM, ph1D, amp1D, indexAt, paraxial, null);
            if (vector)
            {
                var ly = ph1DY != null ? BuildLinearRate(grid, basis, lengthM, ph1DY, amp1DY ?? amp1D, indexAt, paraxial, null) : lx;
                LinearRate = new Complex[2 * _block];
                Array.Copy(lx, 0, LinearRate, 0, _block); Array.Copy(ly, 0, LinearRate, _block, _block);
            }
            else LinearRate = lx;
            if (uppe) _uppe = UppeFactor(grid, basis, indexAt);
            if (_long)
            {
                _kGrid = new double[n]; _kzGrid = new double[M * n];
                for (int i = 0; i < n; i++) { double w = grid.OmegaAbsolute[i]; double ni = w > 0 ? indexAt(w) : double.NaN; _kGrid[i] = w > 0 && !double.IsNaN(ni) ? ni * w / PhysicalConstants.SpeedOfLightMPerS : 0; }
                for (int m = 0; m < M; m++)
                    for (int i = 0; i < n; i++) { double kz2 = _kGrid[i] * _kGrid[i] - basis.K2[m]; _kzGrid[m * n + i] = _kGrid[i] > 0 && kz2 > 0 ? Math.Sqrt(kz2) : 0.0; }
            }
            _nonPositive = Physics.EnvelopeProblem.NonPositiveIndices(grid.OmegaAbsolute);
            Active = (medium != null && medium.IsActive) || _props != null;
            _omegaOverC = grid.OmegaAbsolute.Select(w => w / PhysicalConstants.SpeedOfLightMPerS).ToArray();
            if (_props != null)
            {
                if (_props.IndexChange != null && !_props.IndexChange.DependsOnZ) _dnStatic = _props.IndexChange.AtPoints(basis.X, basis.Y, 0);
                if (_props.Absorption != null && !_props.Absorption.DependsOnZ) _alphaStatic = _props.Absorption.AtPoints(basis.X, basis.Y, 0);
                if (_props.N2Scale != null && !_props.N2Scale.DependsOnZ) _n2Static = _props.N2Scale.AtPoints(basis.X, basis.Y, 0);
            }
            if (medium != null && medium.IsActive && medium.EffectiveRamanFraction > 0)
                (_ramanKernelFreq, _ramanAnisoFreq) = Physics.EnvelopeProblem.RamanKernels(medium.Raman, grid, Vector);
        }

        /// <summary>Refusals of <c>transverse.longitudinal</c> (what it does not carry yet), each naming the element, the key and the fix.</summary>
        private static void CheckLongitudinal(ITransverseBasis basis, NonlinearMedium medium, SpatialProperties props, bool uppe, string id)
        {
            string head = "Element '" + id + "': transverse.longitudinal ";
            if (!uppe) throw new InvalidOperationException(head + "needs transverse.equation \"uppe\" (the longitudinal field belongs to the exact non-paraxial coupling). Set transverse.equation to \"uppe\" or switch transverse.longitudinal off.");
            if (!(basis is CartesianBasis)) throw new InvalidOperationException(head + "needs transverse.model \"cartesian\": the longitudinal field of a linearly or circularly polarised beam varies as cos(phi) or exp(i phi), which the radial (order-0 Hankel) grid cannot hold. Set transverse.model to \"cartesian\".");
            if (medium != null && medium.IsActive)
            {
                if (medium.EffectiveRamanFraction > 0) throw new InvalidOperationException(head + "is not included with a Raman response yet (the Raman tensor with a z component is not modelled). Set physics.raman to false or switch transverse.longitudinal off.");
                if (medium.Rotational != null) throw new InvalidOperationException(head + "is not included with a rotational Raman response yet. Switch off the gas rotational response or transverse.longitudinal.");
                if (medium.HasCubicAnisotropy) throw new InvalidOperationException(head + "is not included with a cubic Kerr anisotropy yet. Use an isotropic medium or switch transverse.longitudinal off.");
                if (medium.ExtraResponses.Count > 0) throw new InvalidOperationException(head + "is not included with a plasma or user response yet (their current has no z component here). Remove the response or switch transverse.longitudinal off.");
            }
            if (props != null && (props.IndexChange != null || props.Absorption != null)) throw new InvalidOperationException(head + "is not included with an index or absorption profile (indexProfile, absorptionProfile, absorbing boundary) yet. Remove it or switch transverse.longitudinal off.");
        }

        /// <summary>Share of the field energy in the longitudinal component E_z = -(k_perp . E_perp) / k_z (propagating modes, positive frequencies):
        /// sum |E_z|^2 / sum (|E_x|^2 + |E_y|^2 + |E_z|^2) of a cartesian k-space state (two blocks [Ex; Ey], layout [m * n + i]).</summary>
        internal static double LongitudinalEnergyFraction(FrequencyGrid grid, CartesianBasis basis, Func<double, double> indexAt, Complex[] stateK)
        {
            int n = grid.N, M = basis.M; double ez = 0, tot = 0;
            for (int i = 0; i < n; i++)
            {
                double w = grid.OmegaAbsolute[i]; double ni = w > 0 ? indexAt(w) : double.NaN;
                if (!(w > 0) || double.IsNaN(ni) || ni <= 0) continue;
                double k = ni * w / PhysicalConstants.SpeedOfLightMPerS;
                for (int m = 0; m < M; m++)
                {
                    double kz2 = k * k - basis.K2[m]; if (kz2 <= 0) continue;
                    var ex = stateK[m * n + i]; var ey = stateK.Length >= 2 * M * n ? stateK[M * n + m * n + i] : Complex.Zero;
                    var z = -(basis.Kx[m] * ex + basis.Ky[m] * ey) / Math.Sqrt(kz2);
                    double a = ex.Real * ex.Real + ex.Imaginary * ex.Imaginary + ey.Real * ey.Real + ey.Imaginary * ey.Imaginary, b = z.Real * z.Real + z.Imaginary * z.Imaginary;
                    tot += a + b; ez += b;
                }
            }
            return tot > 0 ? ez / tot : 0;
        }

        /// <summary>Linear rate per (k mode, frequency): L_1D + i (k_z - k) [+ i kxShift * k_x for walk-off / lateral drift].</summary>
        internal static Complex[] BuildLinearRate(FrequencyGrid grid, ITransverseBasis basis, double lengthM, double[] ph1D, double[] amp1D,
            Func<double, double> indexAt, bool paraxial, double[] kxTilt)
        {
            int n = grid.N, M = basis.M;
            var r = new Complex[M * n];
            var k = new double[n];
            var nIdx = new double[n];
            for (int i = 0; i < n; i++)
            {
                double w = grid.OmegaAbsolute[i];
                nIdx[i] = w > 0 ? indexAt(w) : double.NaN;
                k[i] = w > 0 && !double.IsNaN(nIdx[i]) ? nIdx[i] * w / PhysicalConstants.SpeedOfLightMPerS : 0;
            }
            Parallel.For(0, M, m =>
            {
                double k2 = basis.K2[m];
                for (int i = 0; i < n; i++)
                {
                    var l1 = EnvelopeProblem.Rate(ph1D[i], amp1D[i], lengthM);
                    double ki = k[i];
                    Complex d;
                    if (ki <= 0) d = new Complex(-1e3 / Math.Max(lengthM, 1e-9), 0);
                    else if (paraxial) d = new Complex(0, -k2 / (2 * ki));
                    else if (k2 < ki * ki) d = new Complex(0, Math.Sqrt(ki * ki - k2) - ki);
                    else d = new Complex(-Math.Sqrt(k2 - ki * ki), -ki);
                    if (kxTilt != null) d += new Complex(0, kxTilt[i] * basis.Kx[m]);
                    r[m * n + i] = l1 + d;
                }
            });
            return r;
        }

        /// <summary>
        /// Unidirectional pulse propagation equation (UPPE) coupling: the nonlinear polarisation drives each plane-wave
        /// component with ω² / (2 c² ε0 k_z) instead of the paraxial ω / (2 c ε0 n); relative to the envelope model this is
        /// the exact factor n(ω) ω / (c k_z(ω, k⊥)) = 1 / cos θ (1 on axis, larger for steep components). It is not clamped: it
        /// diverges only as the angle approaches 90 degrees, where the grid must carry no energy (the element warns about the
        /// share of energy beyond <see cref="LargeAngleRad"/> and in evanescent components, <see cref="AngularSpectrum"/>).
        /// Evanescent components (k⊥ above n ω / c) are not driven (factor 0). Before this version the factor was clamped at 10
        /// (angles above 84.3 degrees); no run with its energy below that angle changes.
        /// </summary>
        internal static double[] UppeFactor(FrequencyGrid grid, ITransverseBasis basis, Func<double, double> indexAt)
        {
            int n = grid.N, M = basis.M;
            var f = new double[M * n];
            var k = new double[n];
            for (int i = 0; i < n; i++) { double w = grid.OmegaAbsolute[i]; double ni = w > 0 ? indexAt(w) : double.NaN; k[i] = w > 0 && !double.IsNaN(ni) ? ni * w / PhysicalConstants.SpeedOfLightMPerS : 0; }
            for (int m = 0; m < M; m++)
                for (int i = 0; i < n; i++)
                {
                    double kz2 = k[i] * k[i] - basis.K2[m];
                    f[m * n + i] = k[i] > 0 && kz2 > 0 ? k[i] / Math.Sqrt(kz2) : 0.0;
                }
            return f;
        }

        /// <summary>The conserved z-flux of a lossless forward-UPPE Kerr step, sum cos(theta) |a|^2 = sum (k_z / k) |a|^2 over the positive-frequency propagating
        /// modes of a k-space state (both polarisation blocks when the state holds two), and the plain sum |a|^2 over the same modes.</summary>
        internal static (double Flux, double Power) UppeFlux(FrequencyGrid grid, ITransverseBasis basis, Func<double, double> indexAt, Complex[] stateK)
        {
            var f = UppeFactor(grid, basis, indexAt); int block = f.Length; double sum = 0, power = 0;
            for (int j = 0; j < stateK.Length; j++)
            {
                double fj = f[j % block]; if (!(fj > 0)) continue;
                double a2 = stateK[j].Real * stateK[j].Real + stateK[j].Imaginary * stateK[j].Imaginary;
                sum += a2 / fj; power += a2;
            }
            return (sum, power);
        }

        /// <summary>Angle to the axis (rad) beyond which the paraxial envelope coupling is no longer a good approximation: the
        /// envelope element warns when its input holds at least <see cref="LargeAngleWarnShare"/> of the energy there (1 / cos 0.3 rad = 1.047:
        /// the exact coupling is 4.7 % stronger).</summary>
        public const double LargeAngleRad = 0.3;
        /// <summary>Share of the energy beyond <see cref="LargeAngleRad"/> above which a nonlinear element on the envelope equation warns.</summary>
        public const double LargeAngleWarnShare = 0.01;
        /// <summary>Share of the energy in evanescent components (k⊥ above n ω / c) above which a nonlinear element warns.</summary>
        public const double EvanescentWarnShare = 1e-3;

        /// <summary>
        /// The angular spectrum of a field in k space (layout [m * n + i], the two polarisation blocks when <paramref name="blocks"/> is 2):
        /// the share of the energy of the positive frequencies in evanescent components (k⊥ above n(ω) ω / c; they cannot carry power) and the
        /// share in propagating components steeper than <see cref="LargeAngleRad"/>. Both transforms (Hankel, FFT) are orthogonal, so the
        /// energy of a mode is its squared magnitude. The sum runs over the modes of the grid: a mode counts wholly on one side of the cut.
        /// </summary>
        internal static (double Evanescent, double Steep) AngularSpectrum(FrequencyGrid grid, ITransverseBasis basis, Func<double, double> indexAt, Complex[] stateK, int blocks)
        {
            int n = grid.N, M = basis.M;
            var k2 = new double[n]; bool[] on = new bool[n];
            for (int i = 0; i < n; i++)
            {
                double w = grid.OmegaAbsolute[i]; double ni = w > 0 ? indexAt(w) : double.NaN;
                on[i] = w > 0 && !double.IsNaN(ni) && ni > 0;
                double k = on[i] ? ni * w / PhysicalConstants.SpeedOfLightMPerS : 0; k2[i] = k * k;
            }
            double s2 = Math.Sin(LargeAngleRad); s2 *= s2;
            double tot = 0, ev = 0, steep = 0;
            for (int b = 0; b < blocks; b++)
                for (int m = 0; m < M; m++)
                {
                    double q = basis.K2[m]; int o = b * M * n + m * n;
                    for (int i = 0; i < n; i++)
                    {
                        if (!on[i]) continue;
                        var c = stateK[o + i]; double v = c.Real * c.Real + c.Imaginary * c.Imaginary;
                        tot += v;
                        if (q > k2[i]) ev += v; else if (q > s2 * k2[i]) steep += v;
                    }
                }
            return tot > 0 ? (ev / tot, steep / tot) : (0, 0);
        }

        /// <summary>Why <see cref="DeviceSpec"/> returns null (or null when it does not).</summary>
        public string DeviceUnsupportedReason
        {
            get
            {
                if (!Active) return "linear element";
                if (_chi3 != null) return Physics.EnvelopeProblem.KerrSpectrumDeviceReason;
                if (_long) return "the longitudinal field (transverse.longitudinal), which the device kernels do not have; the CPU runs the element with the same physics";
                if (_props != null)
                {
                    // of the position-dependent properties the device carries a static n2 scale (the glass thickness t(x, y) / d between
                    // curved faces, a user n2Scale that does not vary along z); a Delta n, an absorption or a z-dependent n2 scale stay on the CPU
                    if (_props.IndexChange != null || _props.Absorption != null)
                        return "an index change or absorption across the beam (indexProfile, absorptionProfile or transverse.absorbingBoundary), which the device kernels do not have; the CPU runs the element with the same physics (without these keys it can run on the device)";
                    if (_props.N2Scale != null && _n2Static == null)
                        return "an n2Scale that varies along z, which the device kernels do not have (only a static n2 scale per point); the CPU runs the element with the same physics";
                    if (_m == null || !_m.IsActive) return "position-dependent properties without a nonlinear medium";
                }
                if (_m.Rotational != null && RotationalKernel() == null) return "rotational Raman of a response without a padded kernel";
                // WP MB4: one plasma response (photo-ionisation) runs on the device with its own kernels; the other responses need a C form
                if (_m.ExtraResponses.OfType<Physics.PlasmaResponse>().Count() > 1) return "more than one plasma response";
                var plasmaWhy = _m.ExtraResponses.OfType<Physics.PlasmaResponse>().Select(p => p.SpatialDeviceReason).FirstOrDefault(x => x != null);
                if (plasmaWhy != null) return plasmaWhy;
                var popWhy = _m.ExtraResponses.OfType<Physics.PopulationResponse>().Select(p => p.SpatialDeviceReason).FirstOrDefault(x => x != null);
                if (popWhy != null) return popWhy;
                var others = _m.ExtraResponses.Where(r => !(r is Physics.PlasmaResponse) && !(r is Physics.PopulationResponse)).ToList();
                if (others.Count > 0 && Physics.DeviceResponses.Build(others, out var why) == null) return why;
                if (!(_b is RadialBasis) && !(_b is CartesianBasis)) return "transverse basis " + _b.Kind;
                if (_g.N % 2 != 0) return "odd grid size";
                return null;
            }
        }

        /// <summary>What a device back-end needs to evaluate this problem itself (Kerr, Raman, self-steepening, vector
        /// coupling, UPPE factor; radial or cartesian basis); null when the element uses a feature only the CPU path
        /// implements (<see cref="DeviceUnsupportedReason"/>).</summary>
        private Complex[] RotationalKernel() => (_m.Rotational as Physics.IPaddedKernelResponse)?.PaddedKernelSpectrum(_g.N, _g.DTime);

        public SpatialDeviceSpec DeviceSpec()
        {
            if (DeviceUnsupportedReason != null) return null;
            bool kerr = !_m.ReplaceKerr && _m.N2 != 0;
            double fR = _m.EffectiveRamanFraction;
            var plasma = _m.ExtraResponses.OfType<Physics.PlasmaResponse>().FirstOrDefault();
            var others = _m.ExtraResponses.Where(r => !(r is Physics.PlasmaResponse) && !(r is Physics.PopulationResponse)).ToList();
            var spec = new SpatialDeviceSpec
            {
                N = _g.N, M = _b.M, Vector = Vector, K0 = _k0, N2 = kerr ? _m.N2 : 0, RamanFraction = fR,
                RotationalKernelFreq = _m.Rotational != null ? RotationalKernel() : null,
                Responses = others.Count > 0 ? Physics.DeviceResponses.Build(others, out _) : null,
                Plasma = plasma?.DeviceForm(_g.ReportOmega, _g.OmegaAbsolute), PositiveMask = PositiveMask(),
                Time = _g.Time, TArrivalAtStart = _tArrival0, ElementCarrierGroupDelay = _tauElement, ResponseOmega0 = _g.ReportOmega,
                PointX = _b.X, PointY = _b.Y, PointWeights = _b.Weights,
                RamanKernelFreq = kerr && fR > 0 ? _ramanKernelFreq : null, RamanAnisoFreq = kerr && fR > 0 && Vector ? _ramanAnisoFreq : null,
                SelfSteepening = _m.EnableSelfSteepening, OmegaOffset = _g.OmegaOffsetFromReport(), OmegaCenter = _g.ReportOmega, DTime = _g.DTime,
                LinearRate = LinearRate, LengthM = LengthM, Uppe = _uppe, PointN2Scale = _n2Static,
                N4 = _m.ReplaceKerr ? 0 : _m.N4, N6 = _m.ReplaceKerr ? 0 : _m.N6,
                KerrSaturationIntensityWPerM2 = _m.HasHigherOrderKerr ? _m.KerrSaturationIntensityWPerM2 : double.NaN,
                SpectrumWeight = _kerrQ == null ? null : (double[])_kerrQ.Clone(), CheckInitialState = CheckInitialState, EntryPeakIntensityWPerM2 = EntryPeakIntensity
            };
            Physics.PopulationDeviceSpec Booked(Physics.PopulationResponse p, Physics.PopulationDeviceSpec d)
            {
                d.Report = (z, v) => { for (int m = 0; m < _b.M; m++) p.TallyDevice(v, m, _b.X[m], _b.Y[m], z, _b.Weights[m] > 0 && !double.IsInfinity(_b.Weights[m]) ? _b.Weights[m] : 1, _g.N, _g.Time); };
                return d;
            }
            var pops = _m.ExtraResponses.OfType<Physics.PopulationResponse>().ToList();
            if (pops.Count > 0) spec.Populations = pops.Select(p => Booked(p, p.DeviceForm(_g.ReportOmega))).ToArray();
            if (spec.Plasma?.Populations != null)
                for (int j = 0; j < spec.Plasma.Populations.Length; j++) Booked(plasma.Populations[j], spec.Plasma.Populations[j]);
            if (plasma != null && plasma.Persistence != null) Persisting(spec.Plasma, plasma.Persistence);
            if (plasma != null && spec.Plasma.HotElectrons)
                spec.Plasma.ReportHeat = (z, v) => { for (int m = 0; m < _b.M; m++) plasma.TallyHot(_b.X[m], _b.Y[m], z, LengthM, _b.Weights[m] > 0 && !double.IsInfinity(_b.Weights[m]) ? _b.Weights[m] : 1, v[2 * m + 1], v[2 * m]); };
            if (kerr && Vector && _m.HasCubicAnisotropy) { spec.CubicAnisotropy = _m.KerrAnisotropy; spec.CubicAxes = Physics.EnvelopeProblem.FlatAxes(_m.CubicAxes); }
            if (_b is RadialBasis rb) { spec.Matrix = rb.Matrix; spec.Scale = rb.Scale; }
            else { var cb = (CartesianBasis)_b; spec.Cartesian = true; spec.Nx = cb.Nx; spec.Ny = cb.Ny; }
            return spec;
        }

        /// <summary>A persisting plasma on a device: the start and end states of every transverse point, with the context <see cref="Nonlinear"/>
        /// hands the response (position, depth, time axis).</summary>
        private void Persisting(Physics.PlasmaDeviceSpec spec, Physics.PlasmaPersistence persistence)
        {
            int size = spec.StateSize, M = _b.M;
            var carried = new double[M][];
            ResponseContext At(int m, double z) => new ResponseContext
            {
                T = _g.Time, TArrival = _tArrival0 + _tauElement * (z / LengthM), Z = z, ElementLength = LengthM, X = _b.X[m], Y = _b.Y[m],
                Intensity = new double[_g.N], Omega0 = _g.ReportOmega, ElementId = _id
            };
            spec.PersistInitial = z =>
            {
                var all = new double[M * size];
                for (int m = 0; m < M; m++)
                {
                    carried[m] = persistence.Initial(At(m, z));
                    if (carried[m] != null) Array.Copy(carried[m], 0, all, m * size, size);
                    else
                    {
                        all[m * size] = spec.InitialDensityM3; all[m * size + 1] = spec.InitialNegativeIonDensityM3; all[m * size + 2] = spec.InitialHoleDensityM3;
                        if (spec.HotElectrons) all[m * size + 3] = 1.5 * 1.380649e-23 * spec.LatticeK * spec.InitialDensityM3;
                    }
                }
                return all;
            };
            spec.PersistRecord = (z, ends) =>
            {
                for (int m = 0; m < M; m++)
                {
                    var end = new double[size]; Array.Copy(ends, m * size, end, 0, size);
                    persistence.Record(At(m, z), carried[m], end);
                }
            };
        }

        /// <summary>The n2-spectrum sign check of the first CPU evaluation, for a device (which does not call <see cref="Nonlinear"/>).</summary>
        private void CheckInitialState(Complex[] state)
        {
            if (_kerrQ == null || _kerrQChecked) return;
            NonlinearMedium.CheckKerrSpectrumSupport(_kerrQ, _g.OmegaAbsolute, Physics.EnvelopeProblem.BinEnergy(state, _g.N)); _kerrQChecked = true;
        }

        /// <summary>The peak of |E|^2 (W/m^2) over transverse points and time of a state (wavevector, centred spectra): the scale a
        /// single-precision device kernel divides the intensity by (see <see cref="Physics.EnvelopeDeviceSpec.EntryPeakIntensityWPerM2"/>).</summary>
        private double EntryPeakIntensity(Complex[] state)
        {
            int n = _g.N, M = _b.M;
            var sum = new double[_block];
            for (int off = 0; off < state.Length; off += _block)
            {
                var d = new Complex[_block]; Array.Copy(state, off, d, 0, _block);
                _b.ToSpace(d, n);
                for (int m = 0; m < M; m++)
                {
                    var a = new Complex[n]; Array.Copy(d, m * n, a, 0, n);
                    if (_kerrQ != null) for (int i = 0; i < n; i++) a[i] *= _kerrQ[i];
                    SpectralTransform.FreqToTimeInPlace(a);
                    for (int i = 0; i < n; i++) sum[m * n + i] += a[i].Real * a[i].Real + a[i].Imaginary * a[i].Imaginary;
                }
            }
            return sum.Max();
        }

        /// <summary>1 at omega &gt; 0, 0 at omega &lt;= 0 (centred order), or null when the grid has no bin at omega &lt;= 0: the device keeps the drive
        /// off those bins as <see cref="Nonlinear"/> does (the transverse transform acts at each frequency on its own, so the mask commutes with it).</summary>
        private double[] PositiveMask()
        {
            if (_nonPositive == null) return null;
            var m = Enumerable.Repeat(1.0, _g.N).ToArray();
            foreach (int i in _nonPositive) m[i] = 0;
            return m;
        }

        public double AreaAt(double z) => 1.0; // diffraction is in the linear operator: no area-based step limit

        /// <summary>Position-dependent linear terms at point m: i (omega / c) Delta n E - alpha / 2 E.</summary>
        private Complex StaticRate(Complex e, int i, int m, double[] dn, double[] al)
        {
            double re = al != null ? -0.5 * al[m] : 0, im = dn != null ? _omegaOverC[i] * dn[m] : 0;
            return new Complex(re * e.Real - im * e.Imaginary, re * e.Imaginary + im * e.Real);
        }

        public double Nonlinear(Complex[] state, double z, Complex[] rate)
        {
            int n = _g.N, M = _b.M;
            if (!Active) { Array.Clear(rate, 0, rate.Length); return 0; }
            if (_chi3 != null)
            {
                double b = _chi3.Nonlinear(state, z, rate);
                var other = new Complex[rate.Length];
                b += _rest.Nonlinear(state, z, other);
                for (int i = 0; i < rate.Length; i++) rate[i] += other[i];
                StaticPhaseRate = _rest.StaticPhaseRate;
                return b;
            }
            var kq = _kerrQ;
            if (kq != null && !_kerrQChecked)
            {
                var en = Physics.EnvelopeProblem.BinEnergy(state, n);   // unweighted over the transverse modes
                NonlinearMedium.CheckKerrSpectrumSupport(kq, _g.OmegaAbsolute, en); _kerrQChecked = true;
            }
            var data = new Complex[_block]; Array.Copy(state, 0, data, 0, _block);
            _b.ToSpace(data, n);
            Complex[] dataY = null;
            if (Vector) { dataY = new Complex[_block]; Array.Copy(state, _block, dataY, 0, _block); _b.ToSpace(dataY, n); }
            Complex[] dataZ = null, outZ = null;
            if (_long)
            {
                // E_z = -(k_x E_x + k_y E_y) / k_z per plane wave (Gauss's law of a forward wave), then to space with the transverse components
                var cb = (CartesianBasis)_b; dataZ = new Complex[_block]; outZ = new Complex[_block];
                for (int m = 0; m < M; m++)
                    for (int i = 0; i < n; i++) { double kz = _kzGrid[m * n + i]; if (kz > 0) dataZ[m * n + i] = -(cb.Kx[m] * state[m * n + i] + cb.Ky[m] * state[_block + m * n + i]) / kz; }
                _b.ToSpace(dataZ, n);
            }
            double[] peaks = new double[M];
            bool nl = _m != null && _m.IsActive;
            double fR = nl ? _m.EffectiveRamanFraction : 0;
            bool kerr = nl && _m.HasKerrTerm;
            bool higher = kerr && (_m.N4 != 0 || _m.N6 != 0);
            bool cubic = kerr && Vector && _m.HasCubicAnisotropy;
            double elec = cubic ? (1 - fR) * (1 - _m.KerrAnisotropy) : (1 - fR);   // isotropic share of the electronic Kerr response (1 - fR exactly without the cubic term)
            var rot = nl ? _m.Rotational : null;
            double[] dnS = _dnStatic, alS = _alphaStatic, n2S = _n2Static;
            if (_props != null)
            {
                if (_props.IndexChange != null && dnS == null) dnS = _props.IndexChange.AtPoints(_b.X, _b.Y, z);
                if (_props.Absorption != null && alS == null) alS = _props.Absorption.AtPoints(_b.X, _b.Y, z);
                if (_props.N2Scale != null && n2S == null) n2S = _props.N2Scale.AtPoints(_b.X, _b.Y, z);
            }
            double tArr = _tArrival0 + _tauElement * (z / LengthM);
            double[] pointE = _props != null && (dnS != null || alS != null) ? new double[M] : null;
            // peak intensity over all points and times of this step: the reference of the "field can pay" floor of the plasma (Ionization.UnpaidFloor),
            // so a far-wing point is not judged against its own tiny peak
            double refPeak = double.NaN;
            if (nl && _m.ExtraResponses.Count > 0)
            {
                double gp = 0; var gl = new object();
                Parallel.For(0, M, m =>
                {
                    var q = new Complex[n]; Array.Copy(data, m * n, q, 0, n); SpectralTransform.FreqToTimeInPlace(q);
                    Complex[] qy = null; if (Vector) { qy = new Complex[n]; Array.Copy(dataY, m * n, qy, 0, n); SpectralTransform.FreqToTimeInPlace(qy); }
                    double lp = 0;
                    for (int i = 0; i < n; i++) { double v = q[i].Real * q[i].Real + q[i].Imaginary * q[i].Imaginary + (qy != null ? qy[i].Real * qy[i].Real + qy[i].Imaginary * qy[i].Imaginary : 0); if (v > lp) lp = v; }
                    lock (gl) if (lp > gp) gp = lp;
                });
                refPeak = gp;
            }
            Parallel.For(0, M, m =>
            {
                var ef = new Complex[n];
                Array.Copy(data, m * n, ef, 0, n);
                Complex[] efy = null;
                if (Vector) { efy = new Complex[n]; Array.Copy(dataY, m * n, efy, 0, n); }
                if (pointE != null) { double s = 0; for (int i = 0; i < n; i++) s += ef[i].Real * ef[i].Real + ef[i].Imaginary * ef[i].Imaginary + (efy != null ? efy[i].Real * efy[i].Real + efy[i].Imaginary * efy[i].Imaginary : 0); pointE[m] = s * _b.Weights[m]; }
                if (!nl)
                {
                    for (int i = 0; i < n; i++) data[m * n + i] = StaticRate(ef[i], i, m, dnS, alS);
                    if (Vector) for (int i = 0; i < n; i++) dataY[m * n + i] = StaticRate(efy[i], i, m, dnS, alS);
                    return;
                }
                var e = (Complex[])ef.Clone();
                if (kq != null) for (int i = 0; i < n; i++) e[i] *= kq[i];
                SpectralTransform.FreqToTimeInPlace(e);
                Complex[] ey = null;
                if (Vector) { ey = (Complex[])efy.Clone(); if (kq != null) for (int i = 0; i < n; i++) ey[i] *= kq[i]; SpectralTransform.FreqToTimeInPlace(ey); }
                if (_long)
                {
                    // full-vector isotropic electronic Kerr: N_j = i k0 n2 [ (2/3) (E.E*) E_j + (1/3) (E.E) E_j* ], E.E* = |Ex|^2 + |Ey|^2 + |Ez|^2
                    var ez = new Complex[n]; Array.Copy(dataZ, m * n, ez, 0, n); SpectralTransform.FreqToTimeInPlace(ez);
                    double cK = kerr ? (n2S != null ? n2S[m] : 1.0) * _m.N2 * elec : 0;
                    var ntx = new Complex[n]; var nty2 = new Complex[n]; var ntz = new Complex[n];
                    double pmax = 0, peakDn = 0;
                    for (int i = 0; i < n; i++)
                    {
                        double ii = e[i].Real * e[i].Real + e[i].Imaginary * e[i].Imaginary + ey[i].Real * ey[i].Real + ey[i].Imaginary * ey[i].Imaginary + ez[i].Real * ez[i].Real + ez[i].Imaginary * ez[i].Imaginary;
                        if (ii > pmax) pmax = ii;
                        Complex ee = e[i] * e[i] + ey[i] * ey[i] + ez[i] * ez[i];
                        var ik = Complex.ImaginaryOne * _k0 * cK * (kerr ? _m.KerrSaturation(ii) : 1.0);
                        ntx[i] = ik * (2.0 / 3.0 * ii * e[i] + 1.0 / 3.0 * ee * Complex.Conjugate(e[i]));
                        nty2[i] = ik * (2.0 / 3.0 * ii * ey[i] + 1.0 / 3.0 * ee * Complex.Conjugate(ey[i]));
                        ntz[i] = ik * (2.0 / 3.0 * ii * ez[i] + 1.0 / 3.0 * ee * Complex.Conjugate(ez[i]));
                        if (higher)
                        {
                            double sc4 = n2S != null ? n2S[m] : 1.0;
                            NonlinearMedium.HigherOrderKerrCoefficients(sc4 * _m.N4, sc4 * _m.N6, ii, ee, out double alpha, out Complex beta);
                            var i0 = Complex.ImaginaryOne * _k0;
                            ntx[i] += i0 * (alpha * e[i] + beta * Complex.Conjugate(e[i]));
                            nty2[i] += i0 * (alpha * ey[i] + beta * Complex.Conjugate(ey[i]));
                            ntz[i] += i0 * (alpha * ez[i] + beta * Complex.Conjugate(ez[i]));
                        }
                    }
                    if (pmax > 0)
                        for (int i = 0; i < n; i++)
                        {
                            double ii = e[i].Real * e[i].Real + e[i].Imaginary * e[i].Imaginary + ey[i].Real * ey[i].Real + ey[i].Imaginary * ey[i].Imaginary + ez[i].Real * ez[i].Real + ez[i].Imaginary * ez[i].Imaginary;
                            if (ii < 1e-6 * pmax) continue;
                            var sv = Complex.Conjugate(e[i]) * ntx[i] + Complex.Conjugate(ey[i]) * nty2[i] + Complex.Conjugate(ez[i]) * ntz[i];
                            peakDn = Math.Max(peakDn, Math.Abs(sv.Imaginary / (_k0 * ii)));
                        }
                    SpectralTransform.TimeToFreqInPlace(ntx); SpectralTransform.TimeToFreqInPlace(nty2); SpectralTransform.TimeToFreqInPlace(ntz);
                    if (_m.EnableSelfSteepening)
                        for (int i = 0; i < n; i++) { double f = _g.OmegaAbsolute[i] / _g.ReportOmega; ntx[i] *= f; nty2[i] *= f; ntz[i] *= f; }
                    Array.Copy(ntx, 0, data, m * n, n); Array.Copy(nty2, 0, dataY, m * n, n); Array.Copy(ntz, 0, outZ, m * n, n);
                    peaks[m] = peakDn;
                    return;
                }
                var Ix = new double[n]; var Iy = new double[n]; var I = new double[n];
                for (int i = 0; i < n; i++)
                {
                    Ix[i] = e[i].Real * e[i].Real + e[i].Imaginary * e[i].Imaginary;
                    if (Vector) Iy[i] = ey[i].Real * ey[i].Real + ey[i].Imaginary * ey[i].Imaginary;
                    I[i] = Ix[i] + Iy[i];
                }
                var dnX = new double[n]; var dnY = Vector ? new double[n] : null; var dnI = new double[n];
                double[] dnXY = null, ramXY = null;
                double sc = n2S != null ? n2S[m] : 1.0;
                if (kerr)
                {
                    double[] ram = null, ramX = null, ramY = null;
                    if (fR > 0)
                    {
                        if (Vector && _ramanAnisoFreq != null)
                        {
                            var rxy = new double[n];
                            for (int i = 0; i < n; i++) rxy[i] = (e[i] * Complex.Conjugate(ey[i])).Real;
                            Physics.EnvelopeProblem.VectorRaman(Ix, Iy, I, rxy, _ramanKernelFreq, _ramanAnisoFreq, _g.DTime, out ramX, out ramY, out ramXY);
                        }
                        else ram = Convolution.CircularConvolveWithKernelFreq(I, _ramanKernelFreq, _g.DTime);
                    }
                    for (int i = 0; i < n; i++)
                    {
                        double rx = fR > 0 ? fR * (ramX != null ? ramX[i] : ram[i]) : 0;
                        double ry = fR > 0 ? fR * (ramY != null ? ramY[i] : ram[i]) : 0;
                        double sat = _m.KerrSaturation(I[i]);
                        dnX[i] = sc * _m.N2 * (elec * sat * (Ix[i] + (Vector ? 2.0 / 3.0 * Iy[i] : 0)) + rx);
                        if (Vector) dnY[i] = sc * _m.N2 * (elec * sat * (Iy[i] + 2.0 / 3.0 * Ix[i]) + ry);
                        else if (higher) dnX[i] += sc * I[i] * I[i] * (_m.N4 + _m.N6 * I[i]);
                    }
                }
                if (rot != null)
                {
                    // orientational (rotational Raman) response: anisotropic index tensor (docs/reference/gases.md)
                    if (!Vector) { var c = rot.Convolve(Ix, _g.DTime); for (int i = 0; i < n; i++) dnX[i] += sc * c[i]; }
                    else
                    {
                        var qx = new double[n]; var qy = new double[n]; var qxy = new double[n];
                        for (int i = 0; i < n; i++) { qx[i] = 1.5 * Ix[i] - 0.5 * I[i]; qy[i] = 1.5 * Iy[i] - 0.5 * I[i]; qxy[i] = 1.5 * (e[i] * Complex.Conjugate(ey[i])).Real; }
                        var cx = rot.Convolve(qx, _g.DTime); var cy = rot.Convolve(qy, _g.DTime); var cxy = rot.Convolve(qxy, _g.DTime);
                        dnXY = new double[n];
                        for (int i = 0; i < n; i++) { dnX[i] += sc * cx[i]; dnY[i] += sc * cy[i]; dnXY[i] = sc * cxy[i]; }
                    }
                }
                List<Physics.DispersiveTerm> disp = null;
                if (_m.ExtraResponses.Count > 0)
                {
                    var tl = new double[n]; for (int i = 0; i < n; i++) tl[i] = _g.Time[i] + tArr;
                    var ctx = new ResponseContext
                    {
                        T = _g.Time, TArrival = tArr, TLab = tl, Z = z, ElementLength = LengthM, Intensity = I, IntensityX = Ix, IntensityY = Iy,
                        InstantIntensity = I, Field = null, Omega0 = _g.ReportOmega, CarrierResolved = false, EffectiveAreaM2 = _b.Weights[m], ElementId = _id,
                        X = _b.X[m], Y = _b.Y[m], Spatial = true, Signals = _signals, ReferenceIntensityWPerM2 = refPeak
                    };
                    var ure = new double[n]; var uim = new double[n];
                    disp = Physics.DispersiveResponses.Evaluate(ctx, _m.ExtraResponses, ure, uim, true);
                    for (int i = 0; i < n; i++) { dnX[i] += ure[i]; if (Vector) dnY[i] += ure[i]; dnI[i] += uim[i]; }
                }
                var nt = new Complex[n]; var nty = Vector ? new Complex[n] : null;
                double cc = kerr && Vector ? sc * _m.N2 * elec / 3.0 : 0;
                double kCubic = cubic ? _k0 * sc * _m.N2 * (1 - fR) * _m.KerrAnisotropy : 0;   // the delta_ijkl term: no A_eff, |E|^2 is the intensity
                for (int i = 0; i < n; i++)
                {
                    nt[i] = Complex.ImaginaryOne * _k0 * new Complex(dnX[i], dnI[i]) * e[i];
                    if (Vector)
                    {
                        nty[i] = Complex.ImaginaryOne * _k0 * new Complex(dnY[i], dnI[i]) * ey[i];
                        if (cc != 0)
                        {
                            double sat = _m.KerrSaturation(I[i]);
                            nt[i] += Complex.ImaginaryOne * _k0 * cc * sat * ey[i] * ey[i] * Complex.Conjugate(e[i]);
                            nty[i] += Complex.ImaginaryOne * _k0 * cc * sat * e[i] * e[i] * Complex.Conjugate(ey[i]);
                        }
                        if (higher) Physics.EnvelopeProblem.AddHigherOrder(_k0, sc * _m.N4, sc * _m.N6, I[i], e[i] * e[i] + ey[i] * ey[i], e[i], ey[i], ref nt[i], ref nty[i]);
                        if (dnXY != null) { nt[i] += Complex.ImaginaryOne * _k0 * dnXY[i] * ey[i]; nty[i] += Complex.ImaginaryOne * _k0 * dnXY[i] * e[i]; }
                        if (ramXY != null) { double d = sc * _m.N2 * fR * ramXY[i]; nt[i] += Complex.ImaginaryOne * _k0 * d * ey[i]; nty[i] += Complex.ImaginaryOne * _k0 * d * e[i]; }
                        if (cubic) Physics.EnvelopeProblem.AddCubicTerm(kCubic * _m.KerrSaturation(I[i]), _m.CubicAxes, e[i], ey[i], ref nt[i], ref nty[i]);
                    }
                }
                Complex[] ntP = nt, ntyP = nty;
                if (disp != null)
                {
                    ntP = (Complex[])nt.Clone(); Physics.DispersiveResponses.AddToTime(disp, e, _k0, ntP);
                    if (Vector) { ntyP = (Complex[])nty.Clone(); Physics.DispersiveResponses.AddToTime(disp, ey, _k0, ntyP); }
                }
                double pk = Physics.EnvelopeProblem.PeakIndexChange(e, ey, ntP, ntyP, _k0);
                var nf = nt; SpectralTransform.TimeToFreqInPlace(nf);
                Complex[] nfy = null; if (Vector) { nfy = nty; SpectralTransform.TimeToFreqInPlace(nfy); }
                if (_m.EnableSelfSteepening)
                    for (int i = 0; i < n; i++) { double f = _g.OmegaAbsolute[i] / _g.ReportOmega; nf[i] *= f; if (Vector) nfy[i] *= f; }
                if (kq != null)
                    for (int i = 0; i < n; i++) { nf[i] *= kq[i]; if (Vector) nfy[i] *= kq[i]; }
                if (disp != null)
                {
                    Physics.DispersiveResponses.AddRate(disp, e, _g.OmegaAbsolute, nf, 0, 0, double.PositiveInfinity);
                    if (Vector) Physics.DispersiveResponses.AddRate(disp, ey, _g.OmegaAbsolute, nfy, 0, 0, double.PositiveInfinity);
                }
                if (_props != null)
                {
                    for (int i = 0; i < n; i++) nf[i] += StaticRate(ef[i], i, m, dnS, alS);
                    if (Vector) for (int i = 0; i < n; i++) nfy[i] += StaticRate(efy[i], i, m, dnS, alS);
                }
                Array.Copy(nf, 0, data, m * n, n);
                if (Vector) Array.Copy(nfy, 0, dataY, m * n, n);
                peaks[m] = pk;
            });
            _b.ToK(data, n);
            if (_long)
            {
                // project the polarisation on the transverse plane of each plane wave: rate_t = f [ N_t - k_t (k_perp . N_perp + k_z N_z) / k^2 ]
                _b.ToK(dataY, n); _b.ToK(outZ, n);
                var cb = (CartesianBasis)_b;
                for (int m = 0; m < M; m++)
                    for (int i = 0; i < n; i++)
                    {
                        int q = m * n + i; double kz = _kzGrid[q];
                        if (kz <= 0) { data[q] = Complex.Zero; dataY[q] = Complex.Zero; continue; }
                        double kk = _kGrid[i] * _kGrid[i], f = _uppe[q];
                        Complex sp = (cb.Kx[m] * data[q] + cb.Ky[m] * dataY[q] + kz * outZ[q]) / kk;
                        data[q] = f * (data[q] - cb.Kx[m] * sp); dataY[q] = f * (dataY[q] - cb.Ky[m] * sp);
                    }
            }
            else if (_uppe != null) for (int k = 0; k < _block; k++) data[k] *= _uppe[k];
            // WP fix-8a: the positive-frequency equation, as in the 1-D envelope model (WP P11): no drive at omega <= 0, where the linear
            // term has no index and damps the light (before, light driven there was lost and booked as 'numerical')
            if (_nonPositive != null) for (int m = 0; m < M; m++) foreach (int i in _nonPositive) data[m * n + i] = Complex.Zero;
            Array.Copy(data, 0, rate, 0, _block);
            if (Vector)
            {
                if (!_long) { _b.ToK(dataY, n); if (_uppe != null) for (int k = 0; k < _block; k++) dataY[k] *= _uppe[k]; }
                if (_nonPositive != null) for (int m = 0; m < M; m++) foreach (int i in _nonPositive) dataY[m * n + i] = Complex.Zero;
                Array.Copy(dataY, 0, rate, _block, _block);
            }
            double phaseRate = 0;
            if (pointE != null)
            {
                double emax = pointE.Max();
                for (int m = 0; m < M; m++)
                    if (pointE[m] > 1e-4 * emax)
                        phaseRate = Math.Max(phaseRate, (dnS != null ? _k0 * Math.Abs(dnS[m]) : 0) + (alS != null ? 0.5 * Math.Abs(alS[m]) : 0));
            }
            StaticPhaseRate = phaseRate;
            return _k0 * peaks.Max();
        }
    }

    /// <summary>What a device back-end needs for a <see cref="SpatialEnvelopeProblem"/> (layout [c * M n + m n + i];
    /// spectra in the engine's centred order).</summary>
    public sealed class SpatialDeviceSpec
    {
        public int N, M, Nx, Ny;
        public bool Vector, Cartesian, SelfSteepening;
        public double K0, N2, RamanFraction, OmegaCenter, DTime, LengthM;
        public Complex[] RamanKernelFreq, RamanAnisoFreq, LinearRate;
        /// <summary>Gas rotational Raman: padded kernel spectrum (<see cref="Physics.IPaddedKernelResponse"/>), or null.</summary>
        public Complex[] RotationalKernelFreq;
        /// <summary>Extra time-domain responses as C source (see <see cref="Physics.EnvelopeDeviceSpec.Responses"/>; here per transverse
        /// point: x, y = PointX, PointY, Aeff = PointWeights, intensities |E|^2), or null.</summary>
        public Physics.DeviceResponseCode Responses;
        public double[] Time, PointX, PointY, PointWeights;
        public double TArrivalAtStart, ElementCarrierGroupDelay, ResponseOmega0;
        public double[] OmegaOffset, Uppe, Matrix, Scale;
        /// <summary>Cubic (m3m) Kerr anisotropy sigma (0 = none; WP X3) and the transverse components of the three cubic axes (ux0, uy0, ux1, uy1, ux2, uy2); the
        /// device adds the delta_ijkl term with k = k0 n2 (1 - fR) sigma (m/W) and scales the isotropic electronic share by 1 - sigma.</summary>
        public double CubicAnisotropy;
        public double[] CubicAxes;
        /// <summary>Higher-order and saturating Kerr, and the initial-state hooks, as <see cref="Physics.EnvelopeDeviceSpec"/>.</summary>
        public double N4, N6, KerrSaturationIntensityWPerM2 = double.NaN;
        public bool HasHigherOrderKerr => N4 != 0 || N6 != 0 || !double.IsNaN(KerrSaturationIntensityWPerM2);
        /// <summary>The n2Spectrum weight q(omega) per frequency bin (centred order) on the field the operator reads and on its rate, or null.</summary>
        public double[] SpectrumWeight;
        public Action<Complex[]> CheckInitialState;
        public Func<Complex[], double> EntryPeakIntensityWPerM2;
        /// <summary>Photo-ionisation and plasma (WP MB4): the one <see cref="Physics.PlasmaResponse"/> of the element in device form, run with one
        /// density history per transverse point (intensity |E|^2, as <see cref="SpatialEnvelopeProblem.Nonlinear"/>), or null.</summary>
        public Physics.PlasmaDeviceSpec Plasma;
        /// <summary>The uncoupled user populations of the element, run at every transverse point after the plasma, or null.</summary>
        public Physics.PopulationDeviceSpec[] Populations;
        /// <summary>1 at omega &gt; 0, 0 at omega &lt;= 0 (centred order; the positive-frequency equation, WP fix-8a), or null when every bin is positive.</summary>
        public double[] PositiveMask;
        /// <summary>Static n2 scale per transverse point (<see cref="Models.SpatialProperties.N2Scale"/> when it does not depend on z: the glass
        /// thickness t(x, y) / d of a piece with curved faces, a user <c>n2Scale</c>), or null for 1 everywhere. It multiplies the Kerr, Raman and
        /// orientational terms of the point, not the user or plasma responses (as <see cref="SpatialEnvelopeProblem.Nonlinear"/>).</summary>
        public double[] PointN2Scale;
    }

    /// <summary>Building the transverse field an element starts from, following the transport rules
    /// (docs/reference/transverse.md): exact carried profile, rescaled carried profile, or the element's beam model.</summary>
    public static class TransverseStart
    {
        public static TransverseProfile Initial(TransverseSpec spec, ITransverseBasis basis, PulseField p, IBeamModel beam, Func<double, double> indexAt, string elementId, List<string> notes)
            => Initial(spec, basis, p, beam, indexAt, elementId, notes, out _);

        /// <summary>As above; <paramref name="carried"/> is true when the field is the carried profile itself (exact, or resampled for want of a beam
        /// model), false when it was built from or rescaled to the element's beam model (which, for a tracked beam, already includes curved front faces).</summary>
        public static TransverseProfile Initial(TransverseSpec spec, ITransverseBasis basis, PulseField p, IBeamModel beam, Func<double, double> indexAt, string elementId, List<string> notes, out bool carried)
        {
            carried = false;
            var spectrum = p.SpectralIntensity();
            var bins = TransverseOps.SampleBins(spectrum, spec.SpectralSamples);
            var omegas = bins.Select(b => p.Grid.OmegaAbsolute[b]).ToArray();
            if (bins.Length == 1)
            {
                // one stored frequency: the energy-centroid frequency itself, not the lattice bin next to it (up to half a bin = 4e-7 of the carrier for a 1 ns
                // pulse away), so that a pulse and a cw line at the same carrier see the same device; kept on the bin when the centroid falls in a hole of the spectrum
                double s0 = 0, s1 = 0; for (int i = 0; i < spectrum.Length; i++) { s0 += spectrum[i]; s1 += spectrum[i] * p.Grid.OmegaAbsolute[i]; }
                if (s0 > 0 && spectrum[bins[0]] >= 1e-3 * spectrum.Max() && Math.Abs(s1 / s0 - omegas[0]) <= p.Grid.DOmega) omegas[0] = s1 / s0;
            }
            double wx = double.NaN, wy = double.NaN, R = double.PositiveInfinity;
            if (beam != null) (wx, wy, R) = TransverseOps.BeamAt(beam, 0);
            string mode = spec.Transport;
            if (p.Profile != null && mode != "beam")
            {
                bool exact = mode == "exact" || (mode == "auto" && p.Profile.Exact);
                if (exact)
                {
                    carried = true;
                    notes.Add("transverse field: profile carried exactly from '" + p.Profile.Origin + "'");
                    return ReferenceEquals(p.Profile.Basis, basis) ? p.Profile : TransverseOps.Rescale(p.Profile, basis, double.NaN, double.NaN, double.NaN, indexAt, p.Profile.Origin).WithExact(true);
                }
                if (double.IsNaN(wx))
                {
                    carried = true;
                    notes.Add("transverse field: profile from '" + p.Profile.Origin + "' resampled (no beam model on this element to rescale it to)");
                    return TransverseOps.Rescale(p.Profile, basis, double.NaN, double.NaN, double.NaN, indexAt, p.Profile.Origin);
                }
                notes.Add(string.Format(CultureInfo.InvariantCulture, "transverse field: profile from '{0}' rescaled to this element's beam (w = {1:G4} mm, R = {2:G4} m)", p.Profile.Origin, wx * 1e3, R));
                return TransverseOps.Rescale(p.Profile, basis, wx, wy, R, indexAt, p.Profile.Origin);
            }
            var ip = spec.InitialProfile;
            if (ip != null)
            {
                // explicit size and curvature of the initial field win over the beam model
                double r = ip.GetDouble("radiusM", double.NaN);
                double rx = ip.GetDouble("radiusXM", double.IsNaN(r) ? wx : r), ry = ip.GetDouble("radiusYM", double.IsNaN(r) ? (ip.Has("radiusXM") ? rx : wy) : r);
                wx = rx; wy = double.IsNaN(ry) ? rx : ry;
                if (ip.Has("radiusOfCurvatureM")) R = ip.GetDouble("radiusOfCurvatureM", double.PositiveInfinity);
            }
            if (double.IsNaN(wx) && (string.Equals(ip?.GetString("kind", null), "measured", StringComparison.OrdinalIgnoreCase) || string.Equals(ip?.GetString("kind", null), "tiles", StringComparison.OrdinalIgnoreCase))) wx = wy = 1;   // the map / the tile spec sets the size
            if (double.IsNaN(wx)) throw new InvalidOperationException("element '" + elementId + "' is spatial but has neither a beam model (\"beam\" or inputBeam), an initialProfile.radiusM nor a carried transverse profile.");
            notes.Add(string.Format(CultureInfo.InvariantCulture, "transverse field: from the beam model ({0}, w = {1:G4} mm, R = {2:G4} m)", spec.InitialProfile?.GetString("kind", "gaussian") ?? "gaussian", wx * 1e3, R));
            return TransverseOps.FromShape(basis, spec.InitialProfile, wx, wy, R, indexAt, omegas, elementId);
        }

        private static TransverseProfile WithExact(this TransverseProfile p, bool exact) { p.Exact = exact; return p; }

        /// <summary>Largest beam radius expected in an element (grid sizing).</summary>
        public static double ExpectedRadius(IBeamModel beam, double lengthM, PulseField p, JsonObject initial = null)
        {
            double w = 0;
            if (beam != null) for (int k = 0; k <= 20; k++) { double z = lengthM * k / 20; w = Math.Max(w, Math.Max(beam.RadiusX(z), beam.RadiusY(z))); }
            if (p.Profile != null) { var (a, b) = p.Profile.SecondMomentRadius(); if (!double.IsNaN(a)) w = Math.Max(w, Math.Max(a, b)); }
            if (w == 0 && initial != null)
                w = Math.Max(initial.GetDouble("radiusM", 0), Math.Max(initial.GetDouble("radiusXM", 0), initial.GetDouble("radiusYM", 0)));
            return w;
        }
    }

    /// <summary>
    /// A bulk element (or gap) propagated with a spatial model: diffraction + dispersion + Kerr/Raman/user
    /// responses on a radial or cartesian grid; vector (Jones) fields when the beam carries a y component
    /// (transverse.polarization), optionally with the UPPE nonlinear coupling (transverse.equation).
    /// </summary>
    public sealed class SpatialBulkElement : IActiveElement, Engine.IReportsCarrierPhase
    {
        /// <summary>
        /// Small-scale self-focusing diagnostics on a cartesian grid: the fluence contrast (rms / mean) over the beam core (r &lt; w / 2) at the
        /// entrance and exit, their ratio (<c>smallScaleGain</c>), the peak power over the critical power, and fluence cuts through y = 0
        /// (<c>fluence_in_x</c>, <c>fluence_out_x</c>, <c>x_m</c>) to analyse the ripple spectrum.
        /// </summary>
        private void SmallScaleDiagnostics(ActiveContext ctx, ITransverseBasis basis, double[] fin, double[] fout, double w, PulseField p, FrequencyGrid g)
        {
            double r0 = 0.5 * w; int cnt = 0; double s1 = 0, s2 = 0, o1 = 0, o2 = 0;
            for (int m = 0; m < basis.M; m++)
            {
                if (basis.X[m] * basis.X[m] + basis.Y[m] * basis.Y[m] > r0 * r0) continue;
                cnt++; s1 += fin[m]; s2 += fin[m] * fin[m]; o1 += fout[m]; o2 += fout[m] * fout[m];
            }
            if (cnt > 8 && s1 > 0 && o1 > 0)
            {
                double ci = Math.Sqrt(Math.Max(0, s2 / cnt - Math.Pow(s1 / cnt, 2))) / (s1 / cnt), co = Math.Sqrt(Math.Max(0, o2 / cnt - Math.Pow(o1 / cnt, 2))) / (o1 / cnt);
                ctx.Record.Values["fluenceContrastIn"] = ci; ctx.Record.Values["fluenceContrastOut"] = co;
                if (ci > 1e-12) ctx.Record.Values["smallScaleGain"] = co / ci;
            }
            if (Medium != null && Medium.IsActive && Medium.N2 > 0 && !Medium.ReplaceKerr)
            {
                double lam = 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / g.ReportOmega, n0 = Material.IndexAt(g.ReportOmega);
                double n2Seen = Medium.SelfFocusingN2(p);   // cubic crystals: n2 of the polarisation (WP fix-8a); not positive: defocusing, no critical power
                ctx.Record.Values["peakPowerOverCritical"] = n2Seen > 0 ? PulseMetrics.TemporalPower(p).Max() / (PhysicalConstants.CriticalPowerFactor * lam * lam / (8 * Math.PI * n0 * n2Seen)) : 0.0;
            }
            if (basis.Kind == "cartesian")
            {
                double ymin = basis.Y.Min(x => Math.Abs(x)); var idx = Enumerable.Range(0, basis.M).Where(m => Math.Abs(Math.Abs(basis.Y[m]) - ymin) < 1e-12 * Math.Max(1, Math.Abs(ymin))).Where(m => basis.Y[m] >= 0 || ymin == 0 || true).GroupBy(m => basis.X[m]).Select(gr => gr.First()).OrderBy(m => basis.X[m]).ToArray();
                if (idx.Length > 1)
                {
                    ctx.Record.AddArray("x_m", idx.Select(m => basis.X[m]).ToArray(), "m", "x of the fluence cuts", idx.Length);
                    ctx.Record.AddArray("fluence_in_x", idx.Select(m => fin[m]).ToArray(), "J/m^2", "input fluence along x at y = 0", idx.Length);
                    ctx.Record.AddArray("fluence_out_x", idx.Select(m => fout[m]).ToArray(), "J/m^2", "output fluence along x at y = 0", idx.Length);
                }
            }
        }

        public TransverseSpec Spec { get; set; }
        public NonlinearMedium Medium { get; set; }
        public IBeamModel Beam { get; set; }
        /// <summary>True when <see cref="Beam"/> is the compile-time tracked beam (the compiler may move its start behind a curved or tilted front face), with the index it was built for.</summary>
        public bool BeamFromTracking { get; set; }
        public double TrackedIndex { get; set; } = 1;
        public Material Material { get; set; }
        public double LengthM { get; set; }
        public SpatialProperties Properties { get; set; }
        /// <summary>Curved end faces at normal incidence (set by the compiler; null for flat or tilted faces): the front face's sag screen acts on a
        /// carried profile, the back face's on the field leaving, and with a nonlinear medium the glass thickness t(x, y) / d scales n2
        /// (<see cref="FaceScreen"/>). <see cref="Optics.FaceSet.Outside"/> is the surrounding medium.</summary>
        public Optics.FaceSet Faces { get; set; }
        public List<LinearTerm> Background { get; } = new List<LinearTerm>();
        private List<LinearTerm> Bg(ActiveContext ctx) => ctx.BackgroundOverride ?? Background;
        public string Kind => "spatial";
        public string Description => "spatial " + Spec.Model + " propagation in " + Material?.Name + " (" + LengthM.ToString("G5", CultureInfo.InvariantCulture) + " m" + (Medium != null && Medium.IsActive ? ", nonlinear" : ", linear") + ")";
        public double OutputOmega0 => double.NaN;
        public bool TransverseAware => true;

        /// <summary>
        /// Runs the element; with <c>transverse.adaptiveGrid</c> a run whose exit field has more than <c>boundaryEnergyThreshold</c> of its energy
        /// at the grid edge is discarded and repeated once (up to <c>maxWidenings</c> times) on a grid <c>factor</c> times wider with as many times
        /// more points. The element records <c>boundaryEnergyFraction</c>, <c>gridExtentM</c> and <c>gridWidenings</c>, and raises the validity
        /// flag "gridBoundary" when the final grid still exceeds the threshold.
        /// </summary>
        public PulseField Execute(ActiveContext ctx, PulseField p)
        {
            var rec = ctx.Record;
            var lossBefore = new Dictionary<string, double>(rec.LossJ, StringComparer.OrdinalIgnoreCase);
            int notes0 = rec.Notes.Count, arrays0 = rec.Arrays.Count, warn0 = ctx.Result.Warnings.Count, valid0 = ctx.Result.Validity.Count;
            var values0 = new Dictionary<string, double>(rec.Values);
            var q = ExecuteOnce(ctx, p);
            double thr = Spec.BoundaryEnergyThreshold;
            int widenings = 0; var element = this;
            while (Spec.AdaptiveGrid && widenings < Spec.MaxWidenings && rec.Values.TryGetValue("boundaryEnergyFraction", out double edge) && edge > thr)
            {
                double before = edge;
                // discard the attempt: losses, notes, arrays, warnings and values added by it
                rec.LossJ.Clear(); foreach (var kv in lossBefore) rec.LossJ[kv.Key] = kv.Value;
                rec.Notes.RemoveRange(notes0, rec.Notes.Count - notes0); rec.Arrays.RemoveRange(arrays0, rec.Arrays.Count - arrays0);
                ctx.Result.Warnings.RemoveRange(warn0, ctx.Result.Warnings.Count - warn0); ctx.Result.Validity.RemoveRange(valid0, ctx.Result.Validity.Count - valid0);
                rec.Values.Clear(); foreach (var kv in values0) rec.Values[kv.Key] = kv.Value;
                widenings++;
                element = (SpatialBulkElement)MemberwiseClone();
                element.Spec = Spec.Widened(Math.Pow(Spec.WidenFactor, widenings));
                q = element.ExecuteOnce(ctx, p);
                ctx.Note(string.Format(CultureInfo.InvariantCulture, "adaptive grid: {0:P2} of the energy was at the grid edge (limit {1:P2}); repeated on a grid widened {2} x ({3:G4} mm, {4} points)",
                    before, thr, Math.Pow(Spec.WidenFactor, widenings), rec.Values["gridExtentM"] * 1e3, element.Spec.Model == "radial" ? element.Spec.Points : element.Spec.Nx));
            }
            rec.Values["gridWidenings"] = widenings;
            if (rec.Values.TryGetValue("boundaryEnergyFraction", out double fin) && fin > thr)
                ctx.Result.Flag("gridBoundary", ctx.Element.Id, fin, thr, string.Format(CultureInfo.InvariantCulture,
                    "Element '{0}': {1:P2} of the energy is at the edge of the transverse grid (limit {2:P2}); the result is not valid there. Enlarge transverse.radiusM / halfWidthM or extentFactor{3}.",
                    ctx.Element.Id, fin, thr, Spec.AdaptiveGrid ? ", or raise transverse.adaptiveGrid.maxWidenings" : ", or set transverse.adaptiveGrid to true"));
            return q;
        }

        /// <summary>The surface terms among <paramref name="terms"/> whose angle-resolved factor this element applies on its own (k, omega) field: oblique
        /// (more than 1e-6 rad at the carrier) coated or Fresnel surfaces on a cartesian grid. Marks them so the executor leaves the carried profile alone.
        /// At normal incidence, and on a radial grid, the executor's carried-profile path is unchanged.</summary>
        public List<(InterfaceTerm Term, bool Scalar)> TakeFaces(IEnumerable<LinearTerm> terms, double carrierOmega)
        {
            var list = new List<(InterfaceTerm Term, bool Scalar)>();
            foreach (var t in terms)
            {
                var scalar = t as Engine.ScalarizedTerm;
                if (!((scalar?.Inner ?? t) is InterfaceTerm s)) continue;
                s.AngleInElement = s.AngleResolved && s.Mode != "diffract" && Spec.Model == "cartesian" && Math.Abs(s.Aoi(carrierOmega)) > 1e-6;
                if (s.AngleInElement) list.Add((s, scalar != null));
            }
            return list;
        }

        /// <summary>The energy of a full field in k space, in any unit (only ratios are used).</summary>
        private static double FieldEnergy(Complex[] ex, Complex[] ey, int n, FrequencyGrid g, ITransverseBasis basis)
        {
            double sum = 0;
            foreach (var e in new[] { ex, ey })
            {
                if (e == null) continue;
                var real = (Complex[])e.Clone(); basis.ToSpace(real, n);
                var flu = TransverseOps.Fluence(real, n, g, basis);
                for (int m = 0; m < flu.Length; m++) sum += basis.Weights[m] * flu[m];
            }
            return sum;
        }

        /// <summary>Apply the faces' H(omega, k) to the field in k space; returns the energy after over the energy before.</summary>
        private static double ApplyFaces(List<(InterfaceTerm Term, bool Scalar)> faces, Complex[] ex, Complex[] ey, ITransverseBasis basis, FrequencyGrid g, bool exit)
        {
            if (faces == null || faces.Count == 0) return 1;
            double before = FieldEnergy(ex, ey, g.N, g, basis);
            foreach (var f in faces) AngularCoating.ApplyToState(ex, ey, basis, g.OmegaAbsolute, f.Term, f.Scalar, exit);
            return before > 0 ? FieldEnergy(ex, ey, g.N, g, basis) / before : 1;
        }

        /// <summary>The beam the element's field starts from: the Kerr-lensed beam carried from an earlier kerrLens element (Engine/CarriedBeam.cs)
        /// when <see cref="Beam"/> is the compile-time tracked one and no carried profile exists (a profile holds the lens already), else <see cref="Beam"/>.</summary>
        private IBeamModel StartBeam(ActiveContext ctx, PulseField p)
        {
            var carried = ctx?.Path?.CarriedBeam;
            if (carried == null || !BeamFromTracking || p.Profile != null || ctx.Element == null) return Beam;
            var inside = Engine.CarriedBeam.Inside(ctx.Element, carried);
            string note = "beam: the Kerr-lensed beam carried from '" + ctx.Path.CarriedBeamFrom + "' (" + inside.Describe() + " at the start), not the compile-time tracked beam";
            if (ctx.Record != null && !ctx.Record.Notes.Contains(note)) ctx.Record.Notes.Add(note);
            return inside.ToModel(TrackedIndex);
        }

        private PulseField ExecuteOnce(ActiveContext ctx, PulseField p)
        {
            var g = p.Grid; int n = g.N;
            Func<double, double> idx = w => Material.IndexAt(w);
            var beam = StartBeam(ctx, p);
            double wexp = TransverseStart.ExpectedRadius(beam, LengthM, p, Spec.InitialProfile);
            if (!(wexp > 0)) wexp = !double.IsNaN(Spec.RadiusM) ? Spec.RadiusM : Spec.HalfWidthXM;      // a measured map: the explicit grid
            if (!(wexp > 0)) throw new InvalidOperationException("element '" + ctx.Element.Id + "': cannot size the transverse grid (no beam model and no carried profile).");
            var basis = Spec.CreateBasis(wexp);
            var prof = TransverseStart.Initial(Spec, basis, p, beam, idx, ctx.Element.Id, ctx.Record.Notes, out bool carried);
            basis = prof.Basis;
            ctx.Record.Values["gridExtentM"] = basis.Extent;
            var (sagFront, sagBack, thickness) = PrepareFaces(ctx, prof, carried, g);
            Func<double, double> nOut = Faces?.Outside != null ? (Func<double, double>)Faces.Outside.IndexAt : (_ => 1.0);
            var axis = OmegaAxis.FromGrid(g);
            Executor.Combine(Bg(ctx), axis, out var phX, out var ampX, out var phY, out var ampY);
            double tauEl = Bg(ctx).Sum(b => b.GroupDelayAt(g.FrameOmega));
            var own = new DispersionPoint(); foreach (var b in Bg(ctx)) own += Engine.Executor.Reported(b, g);
            ctx.Own = own;
            double e0 = p.TotalEnergyJ();
            double eyFrac = p.Ay.Sum(c => c.Real * c.Real + c.Imaginary * c.Imaginary) / Math.Max(1e-300, p.Ax.Concat(p.Ay).Sum(c => c.Real * c.Real + c.Imaginary * c.Imaginary));
            bool cubicKerr = Medium != null && Medium.IsActive && Medium.HasCubicAnisotropy;   // XPW: the orthogonal wave needs the y component even for x input
            bool vector = Spec.Polarization == "vector" || (Spec.Polarization == "auto" && (eyFrac > 1e-6 || cubicKerr)) || (prof.DataY != null && Spec.Polarization != "scalar");
            if (Spec.Longitudinal && Medium != null && Medium.IsActive) vector = true;   // an x input generates y through k_y of the projection
            var faces = (ctx.EntryFaces ?? new List<(InterfaceTerm, bool)>()).Concat(ctx.ExitFaces ?? new List<(InterfaceTerm, bool)>()).ToList();
            if (!vector && Spec.Polarization != "scalar" && faces.Any(f => !f.Item2))
            {
                // turning the plane of incidence over the beam's angular spread moves light to y: the field needs both components where the faces move more
                // than 1e-8 of it (the threshold of the carried-profile path)
                var probe = TransverseOps.Expand(p.Ax, g.OmegaAbsolute, prof);
                basis.ToK(probe, n);
                double cross = 0;
                foreach (var f in faces) cross += AngularCoating.ApplyToState((Complex[])probe.Clone(), null, basis, g.OmegaAbsolute, f.Item1, f.Item2, false);
                vector = cross >= 1e-8;
            }
            if (!vector && prof.DataY == null && (Medium == null || !Medium.IsActive) && (Properties == null || !Properties.Any))
            {
                // entry faces: the carried-profile form (exact at the stored frequencies, which are all a linear element propagates)
                foreach (var f in ctx.EntryFaces ?? new List<(InterfaceTerm, bool)>())
                {
                    var carriedP = p.WithSpectrum(p.Ax, p.Ay); carriedP.Profile = prof;
                    var r = AngularCoating.Apply(carriedP, f.Item1, f.Item2, out _, out _, false, true);
                    if (ReferenceEquals(r, carriedP)) continue;
                    ctx.Energy("coating", e0 - r.TotalEnergyJ()); e0 = r.TotalEnergyJ();
                    p = r; prof = r.Profile; prof.DataY = null;   // not vector: the y share is below the threshold
                }
                if (sagFront != null) { prof = prof.Clone(); FaceScreen.Apply(prof, sagFront, nOut, idx, false, 1); }
                var ql = ExecuteLinear(ctx, p, prof, basis, idx, phX, ampX, phY, ampY, wexp, e0);
                foreach (var f in ctx.ExitFaces ?? new List<(InterfaceTerm, bool)>())
                {
                    var r = AngularCoating.Apply(ql, f.Item1, f.Item2, out _, out _, true, true);
                    if (ReferenceEquals(r, ql)) continue;
                    ctx.Energy("coating", ql.TotalEnergyJ() - r.TotalEnergyJ());
                    ql = r; ql.Profile.DataY = null;
                }
                if (sagBack != null) FaceScreen.Apply(ql.Profile, sagBack, idx, nOut, false, 1);
                return ql;
            }
            CheckSpectralSampling(ctx, prof);
            var E = TransverseOps.Expand(p.Ax, g.OmegaAbsolute, prof);
            if (sagFront != null) FaceScreen.Apply(E, g.OmegaAbsolute, sagFront, nOut, idx, false, 1);   // exact at every frequency of the grid
            var fluIn = TransverseOps.Fluence(E, n, g, basis);          // the input fluence (before the transform to k space), for the small-scale diagnostics
            basis.ToK(E, n);
            Complex[] state = E;
            int block = E.Length;
            Complex[] EyK = null;
            if (vector)
            {
                EyK = TransverseOps.ExpandY(p.Ay, g.OmegaAbsolute, prof);
                if (sagFront != null) FaceScreen.Apply(EyK, g.OmegaAbsolute, sagFront, nOut, idx, false, 1);
                basis.ToK(EyK, n);
            }
            double entry = ApplyFaces(ctx.EntryFaces, E, EyK, basis, g, false);
            if (entry != 1) { ctx.Energy("coating", e0 * (1 - entry)); e0 *= entry; }
            if (vector)
            {
                state = new Complex[2 * block];
                Array.Copy(E, 0, state, 0, block); Array.Copy(EyK, 0, state, block, block);
            }
            bool uppe = Spec.Equation == "uppe";
            // the absorbing boundary of a nonlinear element: an absorption in the outer layer, for waves up to a third of the grid's steepest angle
            var props = SpatialProperties.Combine(Properties, thickness);
            bool boundary = Spec.AbsorbingBoundary > 0;
            if (boundary)
            {
                double theta = Math.Min(1.0, Math.Sqrt(basis.K2.Max()) * PhysicalConstants.SpeedOfLightMPerS / (g.CarrierOmega * idx(g.CarrierOmega))) / 3;
                props = SpatialProperties.Combine(props, new SpatialProperties { Absorption = new PointValuesField(TransverseOps.AbsorberAlpha(basis, Spec.AbsorbingBoundary, theta), "absorbing boundary") });
                ctx.Note(string.Format(CultureInfo.InvariantCulture, "absorbing boundary: outer {0:P0} of the grid, as an absorption", Spec.AbsorbingBoundary));
            }
            var prob = new SpatialEnvelopeProblem(g, basis, Medium, LengthM, phX, ampX, idx, Spec.Paraxial, ctx.ArrivalS, tauEl, ctx.Element.Id, props, vector, phY, ampY, uppe, Spec.Longitudinal && Medium != null && Medium.IsActive);
            AngularSpectrumDiagnostics(ctx, basis, g, idx, state, vector ? 2 : 1, uppe);
            if (Spec.Longitudinal && Medium != null && Medium.IsActive)
            {
                ctx.Record.Values["longitudinalEnergyFraction"] = SpatialEnvelopeProblem.LongitudinalEnergyFraction(g, (CartesianBasis)basis, idx, state);
                ctx.Note("longitudinal field in the Kerr term");
            }
            // WP fix-8a: input light at omega <= 0 has no index there and is damped by the linear term: book it by name, not as numerical
            double inputNonPositive = 0;
            {
                double e2 = 0, tot = 0;
                for (int i = 0; i < n; i++)
                {
                    double v = p.Ax[i].Real * p.Ax[i].Real + p.Ax[i].Imaginary * p.Ax[i].Imaginary + (vector ? p.Ay[i].Real * p.Ay[i].Real + p.Ay[i].Imaginary * p.Ay[i].Imaginary : 0);
                    tot += v; if (g.OmegaAbsolute[i] <= 0) e2 += v;
                }
                if (tot > 0 && e2 > 1e-12 * tot) inputNonPositive = e2 / tot * e0;
            }
            if (Properties != null && Properties.Any) ctx.Note("position-dependent properties: " + Properties.Describe());
            var stats = new StepStatistics();
            if (Medium != null) Physics.PopulationResponse.ResetAll(Medium);   // the population states and their ledger start afresh at every pass
            bool fluxBooking = uppe && Medium != null && Medium.IsActive && LengthM > 0;
            var flux0 = fluxBooking ? SpatialEnvelopeProblem.UppeFlux(g, basis, idx, state) : (Flux: 0.0, Power: 0.0);
            var plasma = Engine.Executor.PersistingPlasma(Medium);
            if (Medium != null && (Physics.PopulationResponse.Persisting(Medium) || plasma != null)) stats.AcceptedZ = new List<double> { 0.0 };
            plasma?.Persistence.BeginPass(plasma, basis, g.Time, ctx.ArrivalS, g.ReportOmega);
            if (Medium != null && LengthM > 0 && tauEl > 0 && Physics.LabModulation.Of(Medium.ExtraResponses).Count > 0 && double.IsInfinity(ctx.Run.Run.Stepper.MaxStepM))
            {
                // the 1-D models size their steps from the quadrature error of a lab-time response (Physics/LabModulationStepCap.cs); this one does not
                string msg = string.Format(CultureInfo.InvariantCulture, "a response in lab time (t_lab) turns along this element at its frequencies times n_g / c = {0:G3} s/m, which the error estimate does not see, and the transverse model does not size its steps from it; set stepper.maxStepM to a small fraction of 1 / (f n_g / c) for a modulation at frequency f (check by halving it)", tauEl / LengthM);
                if (!ctx.Record.TermWarnings.Contains(msg)) { ctx.Record.TermWarnings.Add(msg); ctx.Record.Notes.Add(msg); }
            }
            var outS = LengthM > 0 ? Steppers.Propagate(prob, state, ctx.Run.Run.Stepper, stats, ctx.Progress) : state;
            if (Medium != null) foreach (var pop in Physics.PopulationResponse.In(Medium)) pop.Freeze(stats.AcceptedZ);
            plasma?.Persistence.Freeze(stats.AcceptedZ);
            var flux1 = fluxBooking ? SpatialEnvelopeProblem.UppeFlux(g, basis, idx, outS) : (Flux: 0.0, Power: 0.0);
            Complex[] outK = outS, outKy = null;
            if (vector) { outK = new Complex[block]; outKy = new Complex[block]; Array.Copy(outS, 0, outK, 0, block); Array.Copy(outS, block, outKy, 0, block); }
            if (ctx.ExitFaces != null && ctx.ExitFaces.Count > 0 && ReferenceEquals(outK, state)) outK = (Complex[])outK.Clone();
            double exit = ApplyFaces(ctx.ExitFaces, outK, outKy, basis, g, true);
            if (vector) basis.ToSpace(outKy, n);
            basis.ToSpace(outK, n);
            Complex[] ax, ay; TransverseProfile profOut;
            if (vector) { (ax, ay) = TransverseOps.CollapseVector(outK, outKy, basis, g.OmegaAbsolute, ctx.Element.Id, out profOut, Spec.SpectralSamples); ctx.Note("vector (Jones) propagation on the transverse grid" + (cubicKerr ? " (cubic Kerr anisotropy: cross-polarised wave)" : "") + (uppe ? ", UPPE coupling" : "")); }
            else
            {
                ax = TransverseOps.Collapse(outK, basis, g.OmegaAbsolute, ctx.Element.Id, out profOut, Spec.SpectralSamples);
                ay = p.Ay;
                if (p.Ay.Any(c => c != Complex.Zero))
                {
                    ay = new Complex[n];
                    for (int i = 0; i < n; i++) ay[i] = p.Ay[i] * Complex.FromPolarCoordinates((ampY ?? ampX)[i], (phY ?? phX)[i]);
                    ctx.Note("transverse.polarization = scalar: the y component was propagated with the 1-D linear operator only");
                }
                if (uppe) ctx.Note("UPPE coupling");
            }
            if (sagBack != null) FaceScreen.Apply(profOut, sagBack, idx, nOut, false, 1);
            var q = new PulseField(g, ax, ay, p.RepRateHz) { Profile = profOut };
            // diagnostics
            var flu = TransverseOps.Fluence(outK, n, g, basis);
            if (outKy != null) { var fy = TransverseOps.Fluence(outKy, n, g, basis); for (int m = 0; m < flu.Length; m++) flu[m] += fy[m]; }
            ctx.Record.Values["peakFluenceOutJPerM2"] = flu.Max();
            SmallScaleDiagnostics(ctx, basis, fluIn, flu, wexp, p, g);
            ctx.Record.Values["onAxisFluenceOutJPerM2"] = flu[Array.IndexOf(basis.Radius, basis.Radius.Min())];
            RecordBoundary(ctx, basis, flu, double.NaN);
            ctx.Record.Steps = stats; ctx.Record.BIntegralRad = stats.BIntegralRad;
            if (Medium != null) foreach (var rr in Medium.ExtraResponses.OfType<IReportingResponse>()) rr.Report(ctx.Record.Values);
            if (Medium != null && ctx.Result != null)
                foreach (var wr in Medium.ExtraResponses.OfType<Physics.IWarningResponse>())
                    foreach (var w in wr.RunWarnings) { string msg = "Element '" + ctx.Record.Id + "': " + w + "."; if (!ctx.Result.Warnings.Contains(msg)) ctx.Result.Warnings.Add(msg); }
            ctx.Record.Representation = basis.Describe() + " x " + n + " samples";
            stats.Representation = ctx.Record.Representation;
            foreach (var s in stats.Notes) ctx.Note(s);
            foreach (var w in stats.Warnings) { string msg = "Element '" + ctx.Record.Id + "': " + w + "."; if (ctx.Result != null && !ctx.Result.Warnings.Contains(msg)) ctx.Result.Warnings.Add(msg); }
            double e1 = q.TotalEnergyJ();
            if (exit != 1 && exit > 0) { ctx.Energy("coating", e1 / exit - e1); e0 -= e1 / exit - e1; }
            if (inputNonPositive > 0) { ctx.Energy("spectrum at non-positive frequency", inputNonPositive); e0 -= inputNonPositive; }
            // WP fix-8a: the spectrum reached zero frequency (the drive is kept off omega <= 0): flag it as the 1-D model does (WP P11)
            if (Engine.Executor.ReachedZeroFrequency(g, g.OmegaAbsolute.Select(x => x > 0 ? 1.0 : 0.0).ToArray(), ax, vector ? ay : null))   // the spatial linear term blocks omega <= 0 whatever the 1-D amplitude says
            {
                double low = 0, all = 0;
                for (int i = 0; i < n; i++)
                {
                    double v = ax[i].Real * ax[i].Real + ax[i].Imaginary * ax[i].Imaginary + (vector ? ay[i].Real * ay[i].Real + ay[i].Imaginary * ay[i].Imaginary : 0);
                    all += v; if (g.OmegaAbsolute[i] < 0.5 * g.CarrierOmega) low += v;
                }
                double lowFraction = all > 0 ? low / all : 0;
                if (lowFraction > 1e-7)
                {
                    ctx.Result.Flag("zeroFrequency", ctx.Element.Id, lowFraction, 1e-7, string.Format(CultureInfo.InvariantCulture, "Element '{0}': nonlinear broadening reached zero frequency on the transverse grid; {1:G3} of the output energy lies below half the carrier frequency. The element propagated the positive-frequency equation (no drive at omega <= 0, energy kept), which leaves out the third harmonic and the coupling to the conjugate field; the shape near zero frequency depends on that model.", ctx.Element.Id, lowFraction));
                    ctx.Note("the spectrum reached zero frequency: nonlinear drive kept off omega <= 0 (positive-frequency equation)");
                }
            }
            bool absorbs = Bg(ctx).Any(b => b.Mechanism == "absorption") || (Medium?.ResponsesMayAbsorb ?? false) || Properties?.Absorption != null;
            if (boundary && !absorbs) ctx.Record.Values["boundaryEnergyFraction"] = Math.Max(0, e0 - e1) / Math.Max(1e-300, e0);   // the absorber took it: that is the energy that reached the edge
            double spLost = e0 - e1;
            if (Medium != null && Physics.PopulationResponse.In(Medium).Count > 0)
                spLost = Physics.PopulationResponse.Book(Medium, spLost, LengthM, boundary || Bg(ctx).Any(b => b.Mechanism == "absorption") || Properties?.Absorption != null || Physics.PopulationResponse.OthersTakeEnergy(Medium),
                    ctx.Energy, ctx.Record.Values, ctx.Record.Notes);
            if (fluxBooking && flux0.Flux > 0 && flux0.Power > 0 && !boundary && !absorbs && Physics.PopulationResponse.In(Medium).Count == 0)
            {
                // the exact UPPE Kerr step conserves the z-flux sum cos(theta) |E_perp|^2, not sum |E_perp|^2 (which energy is measured as): the difference, taken over the
                // propagating modes (the decay of evanescent input stays with the usual mechanism), is a convention of the energy measure, not a loss. Book it by name; what the flux itself loses is the solver error and stays with the usual mechanism.
                double conv = e0 * ((flux0.Power - flux1.Power) / flux0.Power - (flux0.Flux - flux1.Flux) / flux0.Flux);
                ctx.Energy("uppe flux convention", conv); spLost -= conv;
                ctx.Record.Values["uppeFluxConventionFraction"] = e0 > 0 ? conv / e0 : 0.0;
            }
            ctx.Energy(boundary && !absorbs ? "grid boundary" : absorbs ? "absorption" : (Medium != null && Medium.IsActive ? Medium.EnergyMechanism(false) : "numerical"), spLost);
            return q;
        }

        /// <summary>
        /// Records <c>evanescentEnergyFraction</c> and <c>largeAngleEnergyFraction</c> of the input field (<see cref="AngularSpectrum"/>) and warns, with the fix,
        /// when the evanescent share is above <see cref="EvanescentWarnShare"/> or, on the envelope equation with a nonlinear medium, the share beyond
        /// <see cref="LargeAngleRad"/> is above <see cref="LargeAngleWarnShare"/>.
        /// </summary>
        private void AngularSpectrumDiagnostics(ActiveContext ctx, ITransverseBasis basis, FrequencyGrid g, Func<double, double> idx, Complex[] stateK, int blocks, bool uppe)
        {
            var (ev, steep) = SpatialEnvelopeProblem.AngularSpectrum(g, basis, idx, stateK, blocks);
            ctx.Record.Values["evanescentEnergyFraction"] = ev;
            ctx.Record.Values["largeAngleEnergyFraction"] = steep;
            if (ctx.Result == null) return;
            if (ev > SpatialEnvelopeProblem.EvanescentWarnShare)
            {
                string msg = string.Format(CultureInfo.InvariantCulture,
                    "Element '{0}': {1:P2} of the field energy at the input is in evanescent components (transverse wavenumber above n omega / c; limit {2:P2}). They carry no power, are not driven by the nonlinear polarisation and decay within a wavelength, so the field here is not that of the beam you described. Use a beam waist of at least about one wavelength, or a smoother profile.",
                    ctx.Element.Id, ev, SpatialEnvelopeProblem.EvanescentWarnShare);
                if (!ctx.Result.Warnings.Contains(msg)) ctx.Result.Warnings.Add(msg);
            }
            bool nonlinear = Medium != null && Medium.IsActive;
            if (!uppe && nonlinear && steep + ev > SpatialEnvelopeProblem.LargeAngleWarnShare)
            {
                string msg = string.Format(CultureInfo.InvariantCulture,
                    "Element '{0}': {1:P2} of the field energy propagates more than {2:G2} rad ({3:F0} degrees) from the axis, where the paraxial envelope coupling of the nonlinear term is wrong by more than {4:P1} (limit {5:P1} of the energy). Set transverse.equation to \"uppe\" for the exact non-paraxial coupling of each plane-wave component (the linear diffraction operator is exact already).",
                    ctx.Element.Id, steep + ev, SpatialEnvelopeProblem.LargeAngleRad, SpatialEnvelopeProblem.LargeAngleRad * 180 / Math.PI, 1 / Math.Cos(SpatialEnvelopeProblem.LargeAngleRad) - 1, SpatialEnvelopeProblem.LargeAngleWarnShare);
                if (!ctx.Result.Warnings.Contains(msg)) ctx.Result.Warnings.Add(msg);
            }
        }

        /// <summary>Energy-weighted rms phase step between neighbouring stored frequencies (<see cref="TransverseOps.SpectralPhaseStep"/>) above which
        /// the element warns. For a quadratic phase across a Gaussian beam (a wavefront curvature) the step at radius r is sqrt(2) step_rms r^2 / w^2,
        /// and the share of the energy where it passes pi (where the interpolated phase between the samples aliases; the magnitude is kept) is
        /// exp(-sqrt(2) pi / step_rms): 1.2 % at 1 rad, 1.4e-4 at 0.5 rad.</summary>
        public const double PhaseStepWarnRad = 1.0;

        /// <summary>
        /// How well the stored frequencies of the starting profile resolve its change with frequency, before it is expanded onto every frequency
        /// of the grid (<see cref="TransverseProfile.At(double[], bool)"/>): records <c>spectralPhaseStepRad</c> and <c>spectralSamplingError</c>
        /// (<see cref="TransverseOps.InterpolationError"/> along the phase: the error of the interpolation itself) and warns, with the fix, when the step is above <see cref="PhaseStepWarnRad"/> or the
        /// error above <see cref="Physics.PointwiseScreen.SamplingWarnError"/>.
        /// </summary>
        private void CheckSpectralSampling(ActiveContext ctx, TransverseProfile prof)
        {
            if (prof.Omega.Length < 2) return;
            double step = Math.Max(TransverseOps.SpectralPhaseStep(prof), prof.DataY != null ? TransverseOps.SpectralPhaseStep(prof, true) : 0);
            double err = TransverseOps.InterpolationError(prof, alongPhase: true);
            ctx.Record.Values["spectralPhaseStepRad"] = step;
            ctx.Record.Values["spectralSamplingError"] = err;
            if (step > PhaseStepWarnRad || err > Physics.PointwiseScreen.SamplingWarnError)
            {
                string msg = string.Format(CultureInfo.InvariantCulture,
                    "Element '{0}': the {1} stored frequencies of the starting transverse profile do not resolve how it changes across the spectrum (phase step {2:G3} rad between neighbouring samples, limit {3:G2}; interpolation error {4:G2}, limit {5:G2}): the field between them, and the B-integral and fluence of this element, are approximate. Raise transverse.spectralSamples (of this element, or of the element that made the carried profile) until the step is below the limit",
                    ctx.Element.Id, prof.Omega.Length, step, PhaseStepWarnRad, err, Physics.PointwiseScreen.SamplingWarnError);
                if (!ctx.Result.Warnings.Contains(msg)) ctx.Result.Warnings.Add(msg);
            }
        }

        /// <summary>
        /// The curved faces on the grid: the sag of each face at the grid points (the front one only when the field is the carried profile:
        /// a field built from the tracked beam behind the front face already holds its focusing), the screen checks (phase step below pi
        /// per cell, sag / z_R in the glass below 0.05) and, for a nonlinear medium, the n2 scale t(x, y) / d with t = d - sag_front + sag_back
        /// (the Kerr phase of a thin piece goes with the glass it crosses; valid for d much shorter than z_R). All null without curved faces.
        /// </summary>
        private (double[] Front, double[] Back, SpatialProperties Thickness) PrepareFaces(ActiveContext ctx, TransverseProfile prof, bool carried, FrequencyGrid g)
        {
            if (Faces == null || !Faces.Curved) return (null, null, null);
            string id = ctx.Element.Id, where = "element '" + id + "'";
            var B = prof.Basis;
            double[] sf = null, sb = null; bool avF = false, avB = false;
            if (Faces.Front.Curved) sf = FaceScreen.Sag(B, Faces.Front, where + " front face", out avF);
            if (Faces.Back.Curved) sb = FaceScreen.Sag(B, Faces.Back, where + " back face", out avB);
            if (avF || avB) ctx.Note("curved faces: a radial grid holds round faces only; a face with different x and y radii takes their mean curvature (use a cartesian transverse model)");
            double w0 = g.ReportOmega, lam = 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / w0;
            double nIn = Material.IndexAt(w0), nO = Faces.Outside?.IndexAt(w0) ?? 1.0;
            var (wx, wy) = prof.SecondMomentRadius();
            double wb = Math.Max(wx, double.IsNaN(wy) ? wx : wy);
            double[] front = sf != null && carried ? sf : null;
            if (sf != null && !carried)
                ctx.Note(BeamFromTracking
                    ? "curved front face: the field starts from the tracked beam behind the front face, which includes its focusing (no sag screen; the profile was rescaled)"
                    : "curved front face: the field starts from the element's beam, taken as the beam inside (no sag screen)");
            foreach (var (sag, name) in new[] { (front, "front"), (sb, "back") })
            {
                if (sag == null) continue;
                double step = FaceScreen.PhaseStepAtBeamEdgeRad(prof, sag, nIn - nO);
                if (step > Math.PI)
                {
                    string msg = string.Format(CultureInfo.InvariantCulture, "Element '{0}': the sag phase of the curved {1} face changes by {2:G3} rad between neighbouring grid points at the beam edge (above pi): it is under-sampled and the field after it is aliased. Use more transverse points, a smaller grid extent or a longer radius of curvature.", id, name, step);
                    if (!ctx.Result.Warnings.Contains(msg)) ctx.Result.Warnings.Add(msg);
                }
            }
            double sagMax = Math.Max(sf != null ? FaceScreen.SagOverBeam(B, sf, 1.5 * wb) : 0, sb != null ? FaceScreen.SagOverBeam(B, sb, 1.5 * wb) : 0);
            if (wb > 0)
            {
                double ratio = FaceScreen.ThinElementRatio(sagMax, wb, nIn, lam);
                ctx.Record.Values["faceSagOverRayleighRange"] = ratio;
                if (ratio > 0.05)
                {
                    string msg = string.Format(CultureInfo.InvariantCulture, "Element '{0}': the curved faces' sag over the beam ({1:G3} um) is {2:G3} of the Rayleigh range in the glass (above 0.05): the thin phase screen that models each face is not accurate there (the field diffracts over the sag depth). Use a larger beam or a longer radius of curvature, or treat the result as approximate.", id, sagMax * 1e6, ratio);
                    if (!ctx.Result.Warnings.Contains(msg)) ctx.Result.Warnings.Add(msg);
                }
            }
            ctx.Note("curved faces on the grid: " + (front != null ? "front" + (sb != null ? " and back" : "") : "back") + " face as sag phase screens -(w/c)(n2 - n1) sag(x, y)");
            SpatialProperties thick = null;
            if (Medium != null && Medium.IsActive && LengthM > 0)
            {
                var t = FaceScreen.Thickness(sf, sb, B.M, LengthM);
                int clamped = 0;
                for (int m = 0; m < t.Length; m++) { if (t[m] < 0) { t[m] = 0; clamped++; } t[m] /= LengthM; }
                if (clamped > 0)
                {
                    string msg = string.Format(CultureInfo.InvariantCulture, "Element '{0}': the curved faces meet inside the transverse grid (the glass thickness d - sag_front + sag_back falls to zero at {1} grid points); the Kerr effect is set to zero there. Check the radii and lengthM, or reduce the grid extent.", id, clamped);
                    if (!ctx.Result.Warnings.Contains(msg)) ctx.Result.Warnings.Add(msg);
                }
                thick = new SpatialProperties { N2Scale = new PointValuesField(t, "glass thickness t(x, y) / d between the curved faces") };
                ctx.Note("curved faces: n2 scaled by the glass thickness t(x, y) / d (valid while d is much shorter than the Rayleigh range)");
            }
            return (front, sb, thick);
        }

        /// <summary>
        /// Linear propagation (no Kerr, no position-dependent properties, scalar field): the operator factorises into the
        /// 1-D dispersion of the spectrum and the diffraction exp(i (k_z - k) L) of the profile, so only the profile's
        /// stored frequencies (at most 48) are transformed instead of the whole field. Between them the change of the
        /// spectrum (power lost to evanescent modes, area-weighted phase) is interpolated, as the profile itself is.
        /// The result equals the full propagation at the stored frequencies.
        /// </summary>
        private PulseField ExecuteLinear(ActiveContext ctx, PulseField p, TransverseProfile prof, ITransverseBasis basis, Func<double, double> idx,
            double[] phX, double[] ampX, double[] phY, double[] ampY, double wexp, double e0)
        {
            var g = p.Grid; int n = g.N, nf = prof.Omega.Length, M = basis.M;
            var fluIn = TransverseOps.SampleFluence(prof, p);
            var data = (Complex[])prof.Data.Clone();
            // absorbing boundary: split the length so that the steepest mode on the grid crosses the absorber in one step
            double width = Spec.AbsorbingBoundary;
            int steps = 1;
            if (width > 0 && LengthM > 0)
            {
                double kmin = prof.Omega.Min() * idx(prof.Omega.Min()) / PhysicalConstants.SpeedOfLightMPerS;
                double theta = Math.Min(1.0, Math.Sqrt(basis.K2.Max()) / kmin);
                steps = (int)Math.Min(400, Math.Max(1, Math.Ceiling(LengthM * theta / (width * basis.Extent))));
            }
            double dz = LengthM / steps;
            var absorber = width > 0 ? TransverseOps.AbsorberMask(basis, width) : null;
            // streaming over frequency: the stored frequencies are independent in a linear element, so they are propagated in blocks of B
            // (transverse.frequencyBlock; 0 = all at once). Same arithmetic per frequency, so the result does not depend on B; the propagator
            // holds B frequencies instead of all of them, at the cost of a B-frequency work buffer (a saving for B < nf / 2).
            int B = Spec.FrequencyBlock > 0 ? Math.Min(Spec.FrequencyBlock, nf) : nf;
            var prop = new Complex[M * B];
            var work = B == nf ? data : new Complex[M * B];
            for (int f0 = 0; f0 < nf; f0 += B)
            {
                int nb = Math.Min(B, nf - f0);
                if (nb != B) { prop = new Complex[M * nb]; work = new Complex[M * nb]; }
                System.Threading.Tasks.Parallel.For(0, M, m =>
                {
                    double k2 = basis.K2[m];
                    for (int j = 0; j < nb; j++)
                    {
                        double w = prof.Omega[f0 + j], k = idx(w) * w / PhysicalConstants.SpeedOfLightMPerS;
                        Complex d;
                        if (Spec.Paraxial) d = new Complex(0, -k2 / (2 * k));
                        else if (k2 < k * k) d = new Complex(0, Math.Sqrt(k * k - k2) - k);
                        else d = new Complex(-Math.Sqrt(k2 - k * k), -k);
                        prop[m * nb + j] = Complex.Exp(d * dz);
                    }
                });
                if (!ReferenceEquals(work, data)) for (int m = 0; m < M; m++) Array.Copy(data, m * nf + f0, work, m * nb, nb);
                for (int s = 0; s < steps; s++)
                {
                    basis.ToK(work, nb);
                    for (int k = 0; k < work.Length; k++) work[k] *= prop[k];
                    basis.ToSpace(work, nb);
                    if (absorber != null) for (int m = 0; m < M; m++) { double a = absorber[m]; if (a < 1) for (int j = 0; j < nb; j++) work[m * nb + j] *= a; }
                }
                if (!ReferenceEquals(work, data)) for (int m = 0; m < M; m++) Array.Copy(work, m * nb, data, m * nf + f0, nb);
            }
            if (B < nf) ctx.Note(string.Format(CultureInfo.InvariantCulture, "streamed over frequency: {0} stored frequencies in blocks of {1}", nf, B));
            if (absorber != null) ctx.Note(string.Format(CultureInfo.InvariantCulture, "absorbing boundary: outer {0:P0} of the grid, {1} step{2}", width, steps, steps == 1 ? "" : "s"));
            // collapse each sample: power kept (evanescent modes are lost) and the area-weighted phase go to the spectrum
            var keep = new Complex[nf];
            for (int f = 0; f < nf; f++)
            {
                double s = 0; Complex c = Complex.Zero;
                for (int m = 0; m < M; m++) { var v = data[m * nf + f]; s += basis.Weights[m] * (v.Real * v.Real + v.Imaginary * v.Imaginary); c += basis.Weights[m] * v; }
                var u = c.Magnitude > 0 ? c / c.Magnitude : Complex.One;
                keep[f] = Math.Sqrt(s) * u;
                if (s > 0) { var inv = 1 / keep[f]; for (int m = 0; m < M; m++) data[m * nf + f] *= inv; }
            }
            var ax = new Complex[n]; var ay = (Complex[])p.Ay.Clone();
            bool hasY = p.Ay.Any(c => c != Complex.Zero);
            for (int i = 0; i < n; i++)
            {
                double w = g.OmegaAbsolute[i];
                Complex kf;
                if (nf == 1 || w <= prof.Omega[0]) kf = keep[0];
                else if (w >= prof.Omega[nf - 1]) kf = keep[nf - 1];
                else
                {
                    int lo = 0, hi = nf - 1;
                    while (hi - lo > 1) { int mid = (lo + hi) / 2; if (prof.Omega[mid] <= w) lo = mid; else hi = mid; }
                    double t = (w - prof.Omega[lo]) / (prof.Omega[hi] - prof.Omega[lo]);
                    var c = keep[lo] * (1 - t) + keep[hi] * t;
                    double mag = keep[lo].Magnitude * (1 - t) + keep[hi].Magnitude * t;
                    kf = c.Magnitude > 0 ? c / c.Magnitude * mag : Complex.Zero;
                }
                ax[i] = p.Ax[i] * Complex.FromPolarCoordinates(ampX[i], phX[i]) * kf;
                if (hasY) ay[i] = p.Ay[i] * Complex.FromPolarCoordinates((ampY ?? ampX)[i], (phY ?? phX)[i]);
            }
            if (hasY) ctx.Note("transverse.polarization = scalar: the y component was propagated with the 1-D linear operator only");
            var profOut = new TransverseProfile(basis, (double[])prof.Omega.Clone(), data, ctx.Element.Id);
            var q = new PulseField(g, ax, ay, p.RepRateHz) { Profile = profOut };
            profOut.SampleWeights = TransverseOps.SampleEnergies(profOut, q);
            var flu = TransverseOps.SampleFluence(profOut, q);
            ctx.Record.Values["peakFluenceOutJPerM2"] = flu.Max();
            SmallScaleDiagnostics(ctx, basis, fluIn, flu, wexp, p, g);
            ctx.Record.Values["onAxisFluenceOutJPerM2"] = flu[Array.IndexOf(basis.Radius, basis.Radius.Min())];
            RecordBoundary(ctx, basis, flu, double.NaN);
            ctx.Record.Steps = new StepStatistics { Method = "linear (exact exponential)", Accepted = LengthM > 0 ? steps : 0 };
            if (LengthM > 0) { ctx.Record.Steps.MinStepM = dz; ctx.Record.Steps.MaxStepM = dz; }
            ctx.Record.Representation = basis.Describe() + " x " + nf + " frequency samples (linear: the profile is propagated " + (steps == 1 ? "in one step)" : "in " + steps + " steps)");
            ctx.Record.Steps.Representation = ctx.Record.Representation;
            double e1 = q.TotalEnergyJ();
            if (absorber != null)
            {
                // energy taken by the boundary = loss of the profile samples, weighted by the band energies
                double eb = 0; var wIn = TransverseOps.SampleEnergies(prof, p);
                for (int f = 0; f < nf; f++) eb += wIn[f] * (1 - keep[f].Magnitude * keep[f].Magnitude);
                eb = Math.Max(0, Math.Min(eb, e0 - e1));
                ctx.Record.Values["absorbedAtBoundaryJ"] = eb;
                ctx.Record.Values["absorbedAtBoundaryFraction"] = eb / Math.Max(1e-300, e0);
                ctx.Record.Values["boundaryEnergyFraction"] = eb / Math.Max(1e-300, e0);
                ctx.Energy("grid boundary", eb);
                e0 -= eb;
            }
            ctx.Energy(Bg(ctx).Any(b => b.Mechanism == "absorption") ? "absorption" : "numerical", e0 - e1);
            return q;
        }

        /// <summary>Records the share of the exit energy in the outer 15 % of the grid radius (<c>boundaryEnergyFraction</c>) and the grid extent.</summary>
        private static void RecordBoundary(ActiveContext ctx, ITransverseBasis basis, double[] flu, double unused)
        {
            double edge = 0, tot = 0; double rmax = basis.Extent;
            for (int m = 0; m < basis.M; m++) { double e = flu[m] * basis.Weights[m]; tot += e; if (basis.Radius[m] > 0.85 * rmax) edge += e; }
            ctx.Record.Values["boundaryEnergyFraction"] = tot > 0 ? edge / tot : 0;
            ctx.Record.Values["gridExtentM"] = rmax;
        }
    }
}
