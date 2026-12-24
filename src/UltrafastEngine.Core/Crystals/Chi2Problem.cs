// Chi2Problem.cs -- coupled-wave chi(2) propagation (plus chi(3) SPM / XPM and photo-ionisation with its plasma) of 2 or 3 fields that
// share one time grid, 1-D (assumed Gaussian modes) or spatial (a transverse basis); and what a device back-end needs to run it (1-D, or
// spatial on a radial or cartesian basis: the same pointwise operator per transverse point with area 1, WP G7).
//
// The chi(3) terms are the isotropic vector Kerr effect of the fields split by polarisation: self- and cross-phase modulation and the
// phase-sensitive monomials A_a A_b conj(A_c) (four-wave mixing between fields, Chi2FourWave.cs); a device gets them as a term list.
//
// Classes: Chi2Problem (IPropagationProblem: Nonlinear(state, z, rate), CouplingAt(z), DeviceSpec(), DeviceUnsupportedReason, Plasmas,
//   FourWaveTerms, FourWaveDropped, FourWaveMaxMismatchPerM),
//   Chi2Field (one field), Chi2DeviceSpec (the model for a device), Chi2FourWaveDeviceTerm (one four-wave term of it), Chi2PlasmaDeviceSpec (its plasma term: per-field rate parameters,
//   density-history constants, Drude coefficients)
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using UltrafastEngine.Models;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Pulses;
using UltrafastEngine.Transverse;

namespace UltrafastEngine.Crystals
{
    /// <summary>What a device back-end needs to evaluate a <see cref="Chi2Problem"/> (arrays in the engine's centred order; field j of the
    /// state at j M N, transverse point m of it at m N). XpmFactor / XpmArea are K x K row-major (spatial: XpmArea all 1, the local
    /// intensity); Steepening holds 1 + Omega_offset / Omega_center per field (N per field). Spatial models (M &gt; 1 or a basis): radial
    /// (<see cref="Matrix"/>, <see cref="Scale"/> of <see cref="RadialBasis"/>) or cartesian (<see cref="Nx"/> x <see cref="Ny"/>).</summary>
    public sealed class Chi2DeviceSpec
    {
        public int N, K;
        /// <summary>Transverse points (1 for the 1-D model).</summary>
        public int M = 1;
        /// <summary>True for a spatial model (a transverse basis), also when it has a single point.</summary>
        public bool Spatial, Cartesian;
        public int Nx, Ny;
        /// <summary>Radial basis: the orthogonal Hankel matrix (M x M row-major) and the point scale factors.</summary>
        public double[] Matrix, Scale;
        public bool Shg;
        public double[] Omega0, XpmFactor, XpmArea, Steepening;
        public double N2, LengthM;
        public Complex[] LinearRate;
        public Func<double, (double G0, Complex EPlus)> CouplingAt;
        public Func<double, double> NextBreakpoint;
        /// <summary>Photo-ionisation and plasma (<see cref="Chi2Problem.Plasmas"/>), or null.</summary>
        public Chi2PlasmaDeviceSpec Plasma;
        /// <summary>The four-wave-mixing terms between the fields (Chi2FourWave.cs), in the order the CPU adds them, or null.</summary>
        public Chi2FourWaveDeviceTerm[] Fwm;
    }

    /// <summary>One four-wave-mixing term for a device: rate of field <see cref="D"/> += i <see cref="Coefficient"/> e^{i <see cref="PhasePerM"/> z}
    /// <see cref="Carrier"/> A_A A_B conj(A_C) at every time sample and transverse point. The host evaluates the phase factor at each z, as the
    /// CPU does.</summary>
    public sealed class Chi2FourWaveDeviceTerm
    {
        public int A, B, C, D;
        public double Coefficient, PhasePerM;
        /// <summary>e^{-i offset t} in the engine's centred time order, or null without a frequency offset (shared between terms).</summary>
        public Complex[] Carrier;
    }

    /// <summary>
    /// The plasma term of a 1-D <see cref="Chi2Problem"/> for a device kernel: per field j, <see cref="Stride"/> doubles at j Stride
    /// (<see cref="Parameters"/>; the slot names below). The device evaluates the rate in closed form (no table, so it equals the CPU's
    /// <c>IIonizationRate.Rate</c> to rounding): <see cref="KindMpi"/> W = sigma_K I^K, <see cref="KindKeldysh"/> the Keldysh formula of
    /// <see cref="KeldyshRate.Rate"/>. Each field runs its own density history (<see cref="PlasmaResponse.History"/>) with its own
    /// intensity I_j = |A_j|^2 / A_j; the densities and losses add; the Drude index and the loss act on each field at its own carrier.
    /// </summary>
    public sealed class Chi2PlasmaDeviceSpec
    {
        public const int Stride = 24;
        public const double KindMpi = 0, KindKeldysh = 1;
        /// <summary>Slots of one field's block.</summary>
        public const int Kind = 0, SigmaK = 1, Photons = 2, OmegaRad = 3, MassKg = 4, GapJ = 5, NeutralM3 = 6, RateN0 = 7, AreaM2 = 8, DensityM3 = 9,
            EnergyJ = 10, AvalancheSigma = 11, UMeanJ = 12, InitialDensityM3 = 13, Drude = 14, OmegaTau = 15, K0 = 16, Avalanche = 17,
            RecombinationTimeS = 18, RecombinationBeta = 19, ChargeC = 20, HbarJS = 21, Eps0 = 22, LightMPerS = 23;
        public int K;
        public double[] Parameters;
        /// <summary>ln W of every field's rate (field j at j <see cref="PlasmaDeviceSpec.TableN"/>): what the single-precision kernels read
        /// (the closed forms exist in double only).</summary>
        public Func<double[]> LnRateTable;
        /// <summary>Time step of the density integral (s): T[1] - T[0] of field 0's grid, as the CPU.</summary>
        public double DtS;
        /// <summary>True for <c>ionization.integrator "exponential"</c>: the scan kernel takes the exponential step of <c>PlasmaRates.Exponential</c> (false: forward Euler).</summary>
        public bool Exponential;
        /// <summary>Inverse-bremsstrahlung and ionisation loss on (field 0's switch, as the CPU).</summary>
        public bool Absorption;
        /// <summary>Called by the device back-end with the peak total electron density it found (1/m^3).</summary>
        public Action<double> ReportPeakDensity;
    }

    /// <summary>One field of a coupled-wave problem: its carrier, grid, polarisation role and z-wavevector.</summary>
    public sealed class Chi2Field
    {
        public string Name;
        public string Role;          // "slow" / "fast"
        public double Omega0;
        public FrequencyGrid Grid;
        public double AngleRad;      // angle of k to the reference (signal) direction
        public double[] Kz;          // kz(omega) on Grid (rad/m, absolute)
        public double[] Alpha;       // power absorption (1/m) on Grid, or null
        public double N0, Ng;        // index and group index at the carrier
        public double RadiusM;       // 1-D model: 1/e^2 radius of the assumed Gaussian mode
        public double KxDrift;       // cartesian model: lateral drift (walk-off + non-collinear) dx/dz
        public Complex[] Initial;    // spectrum (1-D: N; spatial: M*N in k-space)
        public bool Generated;       // starts from zero (or noise)
    }

    /// <summary>
    /// Coupled-wave chi(2) propagation (plus chi(3) SPM/XPM) of 2 or 3 fields sharing one time grid, each on its own
    /// carrier. State = [field 0; field 1; (field 2)], each N (1-D, sqrt(W)) or M*N (spatial, k-space, sqrt(W/m^2)).
    ///
    /// Linear: L_j = i [kz_j(w) - kz_j(w_j0) - (w - w_j0)/v_ref] - alpha_j/2 (+ diffraction + lateral drift in
    /// spatial models) -- exact dispersion and group-velocity mismatch of every field.
    /// Three-wave (w3 = w1 + w2):  dA1 = i w1 G O A3 A2* e^{-i phi},  dA2 = i w2 G O A3 A1* e^{-i phi},
    /// dA3 = i w3 G O A1 A2 e^{+i phi}, phi(z) = dk0 z - Phi_QPM(z), G = deff sqrt(2/(eps0 c^3 n1 n2 n3)).
    /// Degenerate SHG: dAF = i wF G O AH AF* e^{-i phi}, dAH = i wF G O AF^2 e^{+i phi}, G = deff sqrt(2/(eps0 c^3 nF^2 nH)).
    /// O is the overlap of the assumed Gaussian modes (1-D model) or 1 (spatial models, local coupling).
    /// Domain-resolved QPM: the sign of d flips at <see cref="Walls"/>; the stepper lands on every wall.
    /// These conserve photon numbers exactly (Manley-Rowe) for any O.
    /// </summary>
    public sealed partial class Chi2Problem : IPropagationProblem, IBreakpoints
    {
        private readonly Chi2Field[] _f;
        private readonly int _n, _M, _K;
        private readonly ITransverseBasis _b;
        private readonly bool _shg;
        private readonly double _gamma, _overlap, _dk0;
        /// <summary>1-D model of crossing beams: the fraction of the coupling left at z, or null.</summary>
        public Func<double, double> Crossing { get; set; }
        private readonly Func<double, double> _qpmPhase;   // Phi_QPM(z) (averaged model) or null
        private readonly Func<double, double> _domainSign; // sign of d(z) (domain model) or null
        private readonly double _n2;
        private readonly bool _steep;
        private readonly double[,] _xpmArea; // 1-D: P/I conversion for SPM (diag) and XPM (off-diag), m^2
        private readonly double[,] _xpmFactor;
        /// <summary>Start (fraction of the half window) and strength (amplitude e-folds at the edge over the crystal) of the absorbing spectral boundary.</summary>
        public const double EdgeStart = 0.9, EdgeStrength = 12;
        public int Length { get; }
        public double LengthM { get; }
        public Complex[] LinearRate { get; }
        public double MaxStepHint { get; }
        /// <summary>Sorted QPM domain-wall positions (domain-resolved model), or null.</summary>
        public double[] Walls { get; set; }
        /// <summary>Photo-ionisation and plasma, one <see cref="PlasmaResponse"/> per field (null: none). Field j drives its own rate model (built at its own carrier,
        /// so the photon order is its own) with its own intensity; the electron densities add. The Drude index and the loss act on every field at its own carrier.
        /// Multiphoton terms that mix colours are not included.</summary>
        public PlasmaResponse[] Plasmas { get; set; }
        private double _peakRho;
        /// <summary>Peak of the total electron density over all rows and steps (1/m^3).</summary>
        public double PeakElectronDensityM3 { get { lock (_rhoLock) return _peakRho; } }
        private readonly object _rhoLock = new object();

        public double NextBreakpoint(double z)
        {
            if (Walls == null || Walls.Length == 0) return double.PositiveInfinity;
            int i = Array.BinarySearch(Walls, z);
            i = i >= 0 ? i + 1 : ~i;
            return i < Walls.Length ? Walls[i] : double.PositiveInfinity;
        }

        public Chi2Problem(Chi2Field[] fields, bool degenerateShg, double gamma, double overlap, double deltaK0, double lengthM,
            ITransverseBasis basis, Func<double, double> qpmPhase, Func<double, double> domainSign, double n2, bool selfSteepening,
            double vRefInv, bool paraxial, double maxStepHint, bool fourWaveMixing = false)
        {
            _f = fields; _K = fields.Length; _shg = degenerateShg; _gamma = gamma; _overlap = overlap; _dk0 = deltaK0;
            _b = basis; _M = basis?.M ?? 1; _n = fields[0].Grid.N; LengthM = lengthM;
            _qpmPhase = qpmPhase; _domainSign = domainSign; _n2 = n2; _steep = selfSteepening; MaxStepHint = maxStepHint;
            Length = _K * _M * _n;
            LinearRate = new Complex[Length];
            for (int j = 0; j < _K; j++)
            {
                var f = fields[j]; var g = f.Grid;
                var ph = new double[_n]; var amp = new double[_n];
                int c = g.CarrierIndex;
                for (int i = 0; i < _n; i++)
                {
                    double w = g.OmegaAbsolute[i];
                    double kz = f.Kz[i];
                    if (double.IsNaN(kz) || w <= 0) { ph[i] = 0; amp[i] = 0; continue; }
                    ph[i] = (kz - f.Kz[c] - (w - f.Omega0) * vRefInv) * lengthM;
                    amp[i] = f.Alpha != null ? Math.Exp(-0.5 * f.Alpha[i] * lengthM) : 1.0;
                    // absorbing spectral boundary: the outer 10 % of the window damps content that would otherwise
                    // wrap around (alias) through the time-domain products; the energy removed is reported
                    double x = Math.Abs(g.OmegaOffset[i]) / (0.5 * g.N * g.DOmega);
                    if (x > EdgeStart) { double u = (x - EdgeStart) / (1 - EdgeStart); amp[i] *= Math.Exp(-EdgeStrength * u * u); }
                }
                Complex[] rate;
                if (basis == null)
                {
                    rate = new Complex[_n];
                    for (int i = 0; i < _n; i++) rate[i] = EnvelopeProblem.Rate(ph[i], amp[i], lengthM);
                }
                else
                {
                    // diffraction uses the field's own index: k = kz / cos(angle) ~ n w / c
                    double cosA = Math.Cos(f.AngleRad);
                    var kx = f.KxDrift != 0 ? Enumerable.Repeat(-f.KxDrift, _n).ToArray() : null;
                    var nArr = new double[_n];
                    for (int i = 0; i < _n; i++) { double w = g.OmegaAbsolute[i]; nArr[i] = w > 0 && !double.IsNaN(f.Kz[i]) ? f.Kz[i] / cosA * PhysicalConstants.SpeedOfLightMPerS / w : 1.0; }
                    rate = SpatialEnvelopeProblem.BuildLinearRate(g, basis, lengthM, ph, amp, w => InterpIndex(g, nArr, w), paraxial, kx);
                }
                Array.Copy(rate, 0, LinearRate, j * _M * _n, rate.Length);
            }
            // 1-D chi(3): one area for every monomial A_a A_b A_c* of the modes u_a u_b u_c u_d, 1/A = 2 int u_a u_b u_c u_d dA
            // (SPM pi w^2/2, XPM of a by b pi (wa^2 + wb^2)/4), times the vector factor 2 (same role) or 2/3 (orthogonal)
            _xpmArea = new double[_K, _K]; _xpmFactor = new double[_K, _K];
            for (int a = 0; a < _K; a++)
                for (int b = 0; b < _K; b++)
                {
                    _xpmArea[a, b] = ModeArea(fields[a].RadiusM, fields[b].RadiusM, fields[b].RadiusM, fields[a].RadiusM);
                    _xpmFactor[a, b] = a == b ? 1.0 : (fields[a].Role == fields[b].Role ? 2.0 : 2.0 / 3.0);
                }
            if (fourWaveMixing && n2 != 0) BuildFourWave(vRefInv);
        }

        /// <summary>A_abcd (m^2) of four normalised Gaussian modes with 1/e^2 radii w: 1/A = 2 int u_a u_b u_c u_d dA,
        /// u = sqrt(2 / (pi w^2)) exp(-r^2 / w^2), so A = pi wa wb wc wd (sum of 1/w^2) / 8.</summary>
        private static double ModeArea(double wa, double wb, double wc, double wd) =>
            Math.PI * wa * wb * wc * wd * (1 / (wa * wa) + 1 / (wb * wb) + 1 / (wc * wc) + 1 / (wd * wd)) / 8;

        private static double InterpIndex(FrequencyGrid g, double[] n, double w)
        {
            double x = (w - g.OmegaAbsolute[0]) / g.DOmega;
            int i = (int)Math.Floor(x);
            if (i < 0) return n[0];
            if (i >= g.N - 1) return n[g.N - 1];
            double t = x - i; return n[i] * (1 - t) + n[i + 1] * t;
        }

        public double AreaAt(double z) => 1.0;

        /// <summary>The coupling at z: g0 = gamma sign(d) O crossing(z) and e^{+i phi}, phi = dk0 z - Phi_QPM(z) (shared by the CPU and a device back-end).</summary>
        public (double G0, Complex EPlus) CouplingAt(double z)
        {
            double phi = _dk0 * z - (_qpmPhase?.Invoke(z) ?? 0);
            double sgn = _domainSign?.Invoke(z) ?? 1.0;
            return (_gamma * sgn * _overlap * (Crossing?.Invoke(z) ?? 1.0), Complex.FromPolarCoordinates(1, phi));
        }

        /// <summary>Why <see cref="DeviceSpec"/> is null (null when it is not).</summary>
        public string DeviceUnsupportedReason => _b != null && !(_b is RadialBasis) && !(_b is CartesianBasis) ? "a spatial chi(2) model on a " + _b.Kind + " basis"
            : _n % 2 != 0 ? "an odd grid size" : (_K != 2 && _K != 3 ? "an unusual field count" : PlasmaUnsupportedReason);

        private string PlasmaUnsupportedReason
        {
            get
            {
                if (Plasmas == null) return null;
                foreach (var p in Plasmas)
                {
                    if (p != null && p.Integrator != Plasmas[0].Integrator) return "fields of one crystal with different ionization.integrator settings";
                    if (p != null && p.Integrator == RateIntegrator.Rk4) return "ionization.integrator \"rk4\" (the device kernels take the Euler or the exponential step only)";
                    if (p == null || p.Channels.Count != 1) return "photo-ionisation with more than one channel per field in a chi(2) crystal";
                    var r = p.Channels[0].Rate;
                    if (!(r is MpiRate) && !(r is KeldyshRate)) return "photo-ionisation with a rate model that has no device form (" + r.Description + ")";
                }
                return null;
            }
        }

        /// <summary>The plasma term for a device, or null without one (spatial models: area 1, the intensity is the local |A|^2).</summary>
        private Chi2PlasmaDeviceSpec PlasmaDeviceSpec()
        {
            if (Plasmas == null) return null;
            int S = Chi2PlasmaDeviceSpec.Stride;
            var q = new double[_K * S];
            var (qe, hbar, eps0) = PlasmaResponse.RateConstants;
            var p0 = Plasmas[0];
            for (int j = 0; j < _K; j++)
            {
                var p = Plasmas[j]; var ch = p.Channels[0]; int o = j * S;
                if (ch.Rate is MpiRate m) { q[o + Chi2PlasmaDeviceSpec.Kind] = Chi2PlasmaDeviceSpec.KindMpi; q[o + Chi2PlasmaDeviceSpec.SigmaK] = m.SigmaK; q[o + Chi2PlasmaDeviceSpec.Photons] = m.K; }
                else
                {
                    var k = (KeldyshRate)ch.Rate;
                    q[o + Chi2PlasmaDeviceSpec.Kind] = Chi2PlasmaDeviceSpec.KindKeldysh; q[o + Chi2PlasmaDeviceSpec.OmegaRad] = k.Omega; q[o + Chi2PlasmaDeviceSpec.MassKg] = k.Mass;
                    q[o + Chi2PlasmaDeviceSpec.GapJ] = k.BandGapJ; q[o + Chi2PlasmaDeviceSpec.NeutralM3] = k.NeutralDensity; q[o + Chi2PlasmaDeviceSpec.RateN0] = k.N0;
                }
                double wj = _f[j].Omega0;
                q[o + Chi2PlasmaDeviceSpec.AreaM2] = _b == null ? _xpmArea[j, j] : 1.0;   // as Nonlinear: W/m^2 = P / A_eff (1-D) or |A|^2 (spatial)
                q[o + Chi2PlasmaDeviceSpec.DensityM3] = ch.DensityM3;
                q[o + Chi2PlasmaDeviceSpec.EnergyJ] = ch.Rate.EnergyJ;
                q[o + Chi2PlasmaDeviceSpec.AvalancheSigma] = p.AvalancheCrossSection(wj, _f[j].N0);   // History: ctx.N0 = the field's index
                q[o + Chi2PlasmaDeviceSpec.UMeanJ] = p.MeanEnergyJ;
                q[o + Chi2PlasmaDeviceSpec.InitialDensityM3] = p.InitialDensityM3;
                q[o + Chi2PlasmaDeviceSpec.Avalanche] = p.Avalanche ? 1 : 0;
                q[o + Chi2PlasmaDeviceSpec.RecombinationTimeS] = p.RecombinationTimeS;
                q[o + Chi2PlasmaDeviceSpec.RecombinationBeta] = p.RecombinationBetaM3PerS;
                // the Drude term of Nonlinear: plasma 0's collision time, field j's carrier and index; d = -Re dn(rho = 1)
                q[o + Chi2PlasmaDeviceSpec.Drude] = -p0.Drude(1.0, wj, _f[j].N0).Re;
                q[o + Chi2PlasmaDeviceSpec.OmegaTau] = wj * p0.CollisionTimeS;
                q[o + Chi2PlasmaDeviceSpec.K0] = wj / PhysicalConstants.SpeedOfLightMPerS;
                q[o + Chi2PlasmaDeviceSpec.ChargeC] = qe; q[o + Chi2PlasmaDeviceSpec.HbarJS] = hbar; q[o + Chi2PlasmaDeviceSpec.Eps0] = eps0;
                q[o + Chi2PlasmaDeviceSpec.LightMPerS] = PhysicalConstants.SpeedOfLightMPerS;
            }
            var t = _f[0].Grid.Time;
            return new Chi2PlasmaDeviceSpec
            {
                K = _K, Parameters = q, DtS = _n > 1 ? t[1] - t[0] : 0, Absorption = p0.Absorption, Exponential = p0.Integrator == RateIntegrator.Exponential,
                ReportPeakDensity = rho => { lock (_rhoLock) if (rho > _peakRho) _peakRho = rho; },
                LnRateTable = () => PlasmaResponse.LnRateTables(Enumerable.Range(0, _K).Select(j => Plasmas[j].Channels[0].Rate).ToArray())
            };
        }

        /// <summary>What a device back-end needs to evaluate this problem itself (1-D, radial or cartesian coupled waves); null when
        /// <see cref="DeviceUnsupportedReason"/> is not.</summary>
        public Chi2DeviceSpec DeviceSpec()
        {
            if (DeviceUnsupportedReason != null) return null;
            var steep = _steep ? new double[_K * _n] : null;
            if (steep != null)
                for (int j = 0; j < _K; j++) { var g = _f[j].Grid; for (int i = 0; i < _n; i++) steep[j * _n + i] = 1.0 + g.CarrierOffset[i] / g.CarrierOmega; }
            var xf = new double[_K * _K]; var xa = new double[_K * _K];
            for (int a = 0; a < _K; a++) for (int b = 0; b < _K; b++) { xf[a * _K + b] = _xpmFactor[a, b]; xa[a * _K + b] = _b == null ? _xpmArea[a, b] : 1.0; }
            var spec = new Chi2DeviceSpec
            {
                N = _n, K = _K, Shg = _shg, Omega0 = _f.Select(f => f.Omega0).ToArray(), N2 = _n2, XpmFactor = xf, XpmArea = xa, Steepening = steep,
                LinearRate = LinearRate, LengthM = LengthM, CouplingAt = CouplingAt, NextBreakpoint = NextBreakpoint, Plasma = PlasmaDeviceSpec(),
                M = _M, Spatial = _b != null,
                Fwm = _fwm.Length == 0 ? null : _fwm.Select(w => new Chi2FourWaveDeviceTerm { A = w.A, B = w.B, C = w.C, D = w.D, Coefficient = w.Coefficient, PhasePerM = w.PhasePerM, Carrier = w.Carrier }).ToArray()
            };
            if (_b is RadialBasis rb) { spec.Matrix = rb.Matrix; spec.Scale = rb.Scale; }
            else if (_b is CartesianBasis cb) { spec.Cartesian = true; spec.Nx = cb.Nx; spec.Ny = cb.Ny; }
            return spec;
        }

        public double Nonlinear(Complex[] state, double z, Complex[] rate)
        {
            int n = _n, M = _M, K = _K, blk = M * n;
            var data = new Complex[K][];
            for (int j = 0; j < K; j++)
            {
                data[j] = new Complex[blk];
                Array.Copy(state, j * blk, data[j], 0, blk);
                _b?.ToSpace(data[j], n);
            }
            var (g0, ePlus) = CouplingAt(z);
            var eMinus = Complex.Conjugate(ePlus);
            double peak = 0; object lk = new object();
            var plasmas = Plasmas;
            var plasma = plasmas?[0];   // collision time and absorption switch (the same for all fields)
            var timeGrid = plasma != null ? _f[0].Grid.Time : null;
            double cLight = PhysicalConstants.SpeedOfLightMPerS;
            Parallel.For(0, M, () => 0.0, (m, st, localPeak) =>
            {
                var t = new Complex[K][];
                for (int j = 0; j < K; j++) { var row = new Complex[n]; Array.Copy(data[j], m * n, row, 0, n); SpectralTransform.FreqToTimeInPlace(row); t[j] = row; }
                var nt = new Complex[K][];
                for (int j = 0; j < K; j++) nt[j] = new Complex[n];
                double lp = localPeak;
                double[] rho = null, ionLoss = null, itot = null;
                if (plasma != null)
                {
                    // each field ionises with its own rate and intensity (W/m^2: P / A_eff in the 1-D model, the local value in a spatial one); the densities add
                    rho = new double[n]; ionLoss = new double[n]; itot = new double[n];
                    var rj = new double[n]; var lj = new double[n]; var ij = new double[n];
                    for (int j = 0; j < K; j++)
                    {
                        double area = _b == null ? _xpmArea[j, j] : 1.0; bool any = false;
                        for (int i = 0; i < n; i++) { ij[i] = (t[j][i].Real * t[j][i].Real + t[j][i].Imaginary * t[j][i].Imaginary) / area; itot[i] += ij[i]; if (ij[i] > 0) any = true; }
                        if (!any && plasmas[j].InitialDensityM3 == 0) continue;
                        plasmas[j].History(new ResponseContext { T = timeGrid, Intensity = ij, Omega0 = _f[j].Omega0, N0 = _f[j].N0 }, rj, lj);
                        for (int i = 0; i < n; i++) { rho[i] += rj[i]; ionLoss[i] += lj[i]; }
                    }
                    double pk = 0; for (int i = 0; i < n; i++) pk = Math.Max(pk, rho[i]);
                    lock (_rhoLock) if (pk > _peakRho) _peakRho = pk;
                }
                for (int i = 0; i < n; i++)
                {
                    if (_shg)
                    {
                        Complex aF = t[0][i], aH = t[1][i];
                        double wF = _f[0].Omega0;
                        nt[0][i] = Complex.ImaginaryOne * wF * g0 * aH * Complex.Conjugate(aF) * eMinus;
                        nt[1][i] = Complex.ImaginaryOne * wF * g0 * aF * aF * ePlus;
                    }
                    else
                    {
                        Complex a1 = t[0][i], a2 = t[1][i], a3 = t[2][i];
                        nt[0][i] = Complex.ImaginaryOne * _f[0].Omega0 * g0 * a3 * Complex.Conjugate(a2) * eMinus;
                        nt[1][i] = Complex.ImaginaryOne * _f[1].Omega0 * g0 * a3 * Complex.Conjugate(a1) * eMinus;
                        nt[2][i] = Complex.ImaginaryOne * _f[2].Omega0 * g0 * a1 * a2 * ePlus;
                    }
                    if (_n2 != 0)
                    {
                        for (int a = 0; a < K; a++)
                        {
                            double dn = 0;
                            for (int b = 0; b < K; b++)
                            {
                                double pb = t[b][i].Real * t[b][i].Real + t[b][i].Imaginary * t[b][i].Imaginary;
                                dn += _xpmFactor[a, b] * (_b == null ? pb / _xpmArea[a, b] : pb);
                            }
                            dn *= _n2;
                            double ka = _f[a].Omega0 / PhysicalConstants.SpeedOfLightMPerS;
                            nt[a][i] += Complex.ImaginaryOne * ka * dn * t[a][i];
                            if (ka * dn > lp) lp = ka * dn;
                        }
                    }

                    if (plasma != null && (rho[i] > 0 || ionLoss[i] > 0))
                    {
                        for (int a = 0; a < K; a++)
                        {
                            double wa = _f[a].Omega0, ka = wa / cLight;
                            var (re, im) = plasma.Drude(rho[i], wa, _f[a].N0);
                            if (plasma.Absorption && itot[i] > 0) im += ionLoss[i] / itot[i] / (2 * ka);   // the energy of the ionisation, shared by intensity
                            nt[a][i] += new Complex(-ka * im, ka * re) * t[a][i];
                            double r = ka * (Math.Abs(re) + im);
                            if (r > lp) lp = r;
                        }
                    }
                }
                if (_fwm.Length > 0) AddFourWave(t, nt, z);
                for (int j = 0; j < K; j++)
                {
                    var nf = nt[j]; SpectralTransform.TimeToFreqInPlace(nf);
                    if (_steep) { var g = _f[j].Grid; for (int i = 0; i < n; i++) nf[i] *= 1.0 + g.CarrierOffset[i] / g.CarrierOmega; }
                    Array.Copy(nf, 0, data[j], m * n, n);
                }
                return lp;
            }, lp => { lock (lk) peak = Math.Max(peak, lp); });
            for (int j = 0; j < K; j++)
            {
                _b?.ToK(data[j], n);
                Array.Copy(data[j], 0, rate, j * blk, blk);
            }
            // step guide: the largest chi(3) / plasma phase rate
            return Math.Max(peak, 1e-30);
        }
    }
}
