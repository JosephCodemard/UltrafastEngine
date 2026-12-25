// SpatialStepper.cs -- spatio-temporal propagation on a device: SpatialEnvelopeProblem (Kerr, Raman, orientational and user responses,
// photo-ionisation and plasma (WP MB4), cubic anisotropy, UPPE factor, a static per-point n2 scale such as the glass thickness t(x, y) / d) and the transverse transforms shared with spatial chi(2) crystals
// (Chi2Stepper). compute.precision mixed / single (WP G7): the operator -- transverse transforms, row FFTs, Kerr and Raman -- from the
// single-precision program; with single also the state and the linear step. PPT or a user ionisation rate keeps the element in double
// (SupportsReduced). The plasma: one density history per transverse point
// (uf_sp_plasma_rate / _scan; MPI, Keldysh, PPT and ADK rates in closed form (single precision: ADK, MPI, Keldysh from the ln W table)), the Drude term at every frequency
// (uf_sp_plasma_dprod, uf_plasma_dadd) or at the carrier.
//
// Classes: DeviceTransverse (ToSpace(src, dst), ToK(data, dst): radial Hankel matrix or cartesian 2-D FFT, in either precision),
//   SpatialStepper (MemoryNeeded(spec), SupportsReduced(spec), Precision)
using System;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Transverse;

namespace UltrafastEngine.Plugins.Gpu
{
    /// <summary>
    /// The transverse transforms of a spatial state on a device, for <c>comp</c> components of M points x n samples each (component c,
    /// point m, sample i at c M n + m n + i): radial -- the orthogonal Hankel matrix as a real matrix product over all frequencies at once
    /// (cuBLAS DGEMM when available in double), then the point scale; cartesian -- the
    /// 2-D FFT over the transverse axes for every sample. Mirrors <see cref="ITransverseBasis.ToSpace"/> / <see cref="ITransverseBasis.ToK"/>.
    /// With <c>single</c> the buffers hold float pairs and the kernels of the single-precision program run.
    /// </summary>
    internal sealed class DeviceTransverse : IDisposable
    {
        private readonly GpuStream S;
        private readonly GpuContext C;
        private readonly int _n, _M, _comp, _block, _len;
        private readonly bool _cart, _single;
        private readonly GpuFft _fftX, _fftY;
        private readonly GpuBuffer _Tm, _Sc;

        /// <param name="buf">allocator of the owning stepper (it frees the buffers)</param>
        public DeviceTransverse(GpuStream s, Func<long, GpuBuffer> buf, int n, int M, int comp, bool cartesian, int nx, int ny, double[] matrix, double[] scale, bool single)
        {
            S = s; C = s.Context; _n = n; _M = M; _comp = comp; _block = M * n; _len = comp * _block; _cart = cartesian; _single = single;
            if (cartesian)
            {
                // element (ix, iy, i) of component c at c block + (ix Ny + iy) n + i
                if (ny > 1) _fftY = new GpuFft(s, ny, comp * nx * n, n, ny * n, n, false, (long)comp * _block, single);
                _fftX = new GpuFft(s, nx, comp * ny * n, ny * n, nx * ny * n, ny * n, false, (long)comp * _block, single);
            }
            else
            {
                _Tm = buf(8L * M * M); S.WriteReal(_Tm, matrix, single);
                _Sc = buf(8L * M); S.WriteReal(_Sc, scale, single);
            }
        }

        /// <summary>Device bytes of the transforms' own buffers (matrix and scale; the cartesian FFT scratch).</summary>
        public static long MemoryNeeded(int n, int M, int comp, bool cartesian) => cartesian ? 16L * comp * M * n + 16L * M : 8L * ((long)M * M + M);

        private string K(string name) => _single ? name + Kernels.SingleSuffix : name;

        /// <summary>Wavevector -> space, from <paramref name="src"/> into <paramref name="dst"/>.</summary>
        public void ToSpace(GpuBuffer src, GpuBuffer dst)
        {
            if (_cart)
            {
                S.Copy(src, 0, dst, 0, (_single ? 8L : 16L) * _len);
                Fft2(dst, +1);
                return;
            }
            for (int c = 0; c < _comp; c++) MatMul(src, dst, c);
            S.Launch(K("uf_rowscale"), C.Groups(_len), dst, _Sc, _n, _M, _len, 1);
        }

        /// <summary>Space -> wavevector from <paramref name="data"/> (overwritten) into <paramref name="dst"/>.</summary>
        public void ToK(GpuBuffer data, GpuBuffer dst)
        {
            if (_cart) { Fft2(data, -1); S.Copy(data, 0, dst, 0, (_single ? 8L : 16L) * _len); return; }
            S.Launch(K("uf_rowscale"), C.Groups(_len), data, _Sc, _n, _M, _len, 0);
            for (int c = 0; c < _comp; c++) MatMul(data, dst, c);
        }

        /// <summary>dst block c = T (M x M) x src block c (each block an M x 2n real matrix).</summary>
        private void MatMul(GpuBuffer src, GpuBuffer dst, int c)
        {
            long off = 2L * c * _block;
            int cols = 2 * _n;
            if (!_single && S.VendorDgemmRowMajor(_Tm, src, dst, _M, cols, _M, off, off)) return;
            S.Launch(K("uf_matmul"), C.Groups((long)_M * cols), _Tm, src, dst, _M, _M, cols, (int)off, (int)off);
        }

        /// <summary>Cartesian transverse 2-D FFT for every sample: -1 space (centred) -> k (standard order); +1 back
        /// with 1/(Nx Ny). The swaps of halves are sign alternations on the k side.</summary>
        private void Fft2(GpuBuffer d, int sign)
        {
            if (sign < 0)
            {
                _fftY?.Transform(d, -1, false); _fftY?.AlternateSign(d);
                _fftX.Transform(d, -1, false); _fftX.AlternateSign(d);
            }
            else
            {
                if (_fftY != null) { _fftY.AlternateSign(d); _fftY.Transform(d, +1, true); }
                _fftX.AlternateSign(d); _fftX.Transform(d, +1, true);
            }
        }

        public void Dispose() { _fftX?.Dispose(); _fftY?.Dispose(); }
    }


    /// <summary>
    /// Spatio-temporal envelope propagation (<see cref="SpatialEnvelopeProblem"/>) on a device. The nonlinear operator
    /// mirrors the CPU: transverse transform to space (<see cref="DeviceTransverse"/>), batched FFT to time for every transverse
    /// point, pointwise Kerr / Raman / vector coupling (and the gas rotational Raman response as a padded linear convolution per point),
    /// back to frequency, self-steepening, transform back to wavevector space and the UPPE factor. compute.precision mixed / single:
    /// the operator in single precision (<see cref="SupportsReduced"/>), with single also the state and the linear step (<see cref="DeviceStepper"/>).
    /// </summary>
    public sealed class SpatialStepper : DeviceStepper
    {
        private readonly SpatialDeviceSpec _p;
        private readonly int _n, _M, _comp, _block, _nsig, _raman, _rot, _nrot, _m;
        private readonly GpuFft _fftRows, _fftRaman, _fftRot;
        private readonly DeviceTransverse _tr;
        private readonly GpuBuffer _X, _Y, _Cr, _K, _Kb, _F, _P, _D, _Up, _Q, _Kr;
        private readonly double[] _rowPeaks;
        private readonly string _user;
        private readonly GpuBuffer _U, _tn, _Fl, _px, _py, _pa;
        private readonly double _dtResp, _lambda0;
        private readonly GpuBuffer _Ns;             // per-point n2 scale (SpatialDeviceSpec.PointN2Scale), else a placeholder
        private readonly GpuBuffer _Cu;             // the cubic axes (6 doubles) of a cubic Kerr anisotropy (WP X3), else a placeholder
        private readonly bool _op, _mixed;          // operator in single precision; with the state in double (mixed)
        private readonly GpuBuffer _Sf, _Rf, _PartOp;
        // plasma (WP MB4, PlasmaDeviceSpec): intensity, rates and birth-phase deficit per channel and point, table, closed-form parameters, channel data,
        // per-point ionised densities and peaks, Drude index per point, its product with the field, the spectral factor
        private readonly PlasmaDeviceSpec _pl;
        private readonly GpuBuffer _plI, _plW, _plTab, _plPrm, _plDens, _plEnergy, _plIon, _plPeak, _plLnF, _plDef, _plD, _plP, _plS;
        private readonly GpuBuffer _plRef, _plRefPart;   // the peak |E|^2 (this evaluation, all of them) and its per-group partials
        private readonly int _plRefGroups;
        private readonly string[] _pop;                    // the generated kernel of each uncoupled population (PopulationKernel)
        private readonly GpuBuffer[] _popRes;
        private readonly double[][] _popHost;
        private GpuBuffer _popTime, _popX, _popY;
        private readonly bool _plExt;                     // the extended kernel (stages, ions, holes, persistence, MO-ADK)
        private readonly GpuBuffer _plC, _plCh, _plInit, _plEnds, _plTally, _plDh, _plSh;
        private readonly double[] _plEndsHost;
        private readonly GpuBuffer _plHeat;
        private readonly double[] _plHeatHost;
        private readonly string _cplRk4;                   // the generated rk4 kernel of coupled populations, their output kernels and buffers
        private readonly string[] _cpl;
        private readonly GpuBuffer _cplRec, _cplErr;
        private readonly GpuBuffer[] _cplRes;
        private readonly double[][] _cplHost;
        private readonly double[] _cplErrHost;
        private readonly double _plScale;
        private readonly double _plDt;
        private readonly GpuBuffer _Wi;             // SpatialDeviceSpec.SpectrumWeight on the field, operator precision, or null (the rate's is in _F)
        private readonly double _invSat;            // 1 / I_sat (0: no saturation)
        private double _invI = 1, _h4, _h6;         // the scaled higher-order coefficients (Prepare)

        /// <summary>Whether every ionisation channel has a rate the single-precision kernels reproduce within their acceptance limits: MPI and
        /// Keldysh and ADK (from the table in single). The PPT table is not accepted: its kinks at the channel closings give 1.7e-6 in energy (limit 1e-6).</summary>
        private static bool SingleRates(PlasmaDeviceSpec pl)
        {
            if (pl == null) return true;
            if (pl.UsesExtensions) return false;
            for (int k = 0; k < pl.Channels; k++) {
                double kind = pl.RateParameters[k * PlasmaDeviceSpec.RateStride];
                if (kind == PlasmaDeviceSpec.RateKindTable || kind == PlasmaDeviceSpec.RateKindPpt) return false;
            }
            return true;
        }

        /// <summary>Whether <paramref name="p"/> can run in reduced (mixed or single) precision: not with a PPT or user ionisation rate, with power-of-two sizes (the built-in FFT, also across a cartesian grid and of the padded orientational convolution).</summary>
        public static bool SupportsReduced(SpatialDeviceSpec p) => p.Populations == null && SingleRates(p.Plasma) && GpuFft.BuiltInSupports(p.N)
            && (p.RotationalKernelFreq == null || GpuFft.BuiltInSupports(p.RotationalKernelFreq.Length))
            && (!p.Cartesian || (GpuFft.BuiltInSupports(p.Nx) && (p.Ny == 1 || GpuFft.BuiltInSupports(p.Ny))));

        /// <summary>The arithmetic this stepper runs (Double when reduced precision was asked for an element that <see cref="SupportsReduced"/> rejects).</summary>
        public DevicePrecision Precision => Single ? DevicePrecision.Single : _mixed ? DevicePrecision.Mixed : DevicePrecision.Double;

        public SpatialStepper(GpuStream s, SpatialDeviceSpec p, bool allowVendor = true) : this(s, p, allowVendor, DevicePrecision.Double) { }

        public SpatialStepper(GpuStream s, SpatialDeviceSpec p, bool allowVendor, DevicePrecision precision)
            : base(s, (p.Vector ? 2 : 1) * p.M, p.N, p.LinearRate, p.LengthM, p.M + 4, precision == DevicePrecision.Single && SupportsReduced(p))
        {
            _p = p; _n = p.N; _M = p.M; _comp = p.Vector ? 2 : 1; _block = _M * _n;
            _op = precision != DevicePrecision.Double && SupportsReduced(p);
            _mixed = _op && !Single;
            if (_op) C.EnsureSingle();
            int ob = _op ? 8 : 16;                  // bytes of one complex operator element
            bool ramanOn = p.RamanKernelFreq != null && p.RamanFraction > 0 && p.N2 != 0;
            _raman = !ramanOn ? 0 : (!p.Vector || p.RamanAnisoFreq == null ? 1 : 2);
            _nsig = _raman == 2 ? 5 : 1;
            _fftRows = new GpuFft(s, _n, _comp * _M, allowVendor, _op);
            if (_raman > 0) _fftRaman = new GpuFft(s, _n, _nsig * _M, allowVendor, _op);
            _tr = new DeviceTransverse(s, Buf, _n, _M, _comp, p.Cartesian, p.Nx, p.Ny, p.Matrix, p.Scale, _op);
            _X = Buf(Len * (long)ob); _Y = Buf(Len * (long)ob);
            _Cr = Buf((long)_nsig * _block * ob);
            if (_raman > 0)
            {
                _K = Buf(_n * (long)ob); S.WriteComplex(_K, Natural(p.RamanKernelFreq, 1), _op);
                _Kb = Buf(_n * (long)ob); S.WriteComplex(_Kb, Natural(_raman == 2 ? p.RamanAnisoFreq : p.RamanKernelFreq, 1), _op);
            }
            else { _K = _Cr; _Kb = _Cr; }
            _invSat = double.IsNaN(p.KerrSaturationIntensityWPerM2) ? 0 : 1.0 / p.KerrSaturationIntensityWPerM2;
            _h4 = p.N4; _h6 = p.N6;
            var q = p.SpectrumWeight == null ? null : Natural(p.SpectrumWeight);
            if (q != null) { _Wi = Buf(_n * 8L); S.WriteReal(_Wi, q, _op); }
            if (p.SelfSteepening || p.PositiveMask != null || q != null)   // the positive-frequency equation (WP fix-8a): no drive at omega <= 0, as the CPU
            {
                var f = new double[_n];
                var om = Natural(p.OmegaOffset);
                var pm = p.PositiveMask == null ? null : Natural(p.PositiveMask);
                for (int i = 0; i < _n; i++) f[i] = (p.SelfSteepening ? 1.0 + om[i] / p.OmegaCenter : 1.0) * (pm == null ? 1.0 : pm[i]) * (q == null ? 1.0 : q[i]);
                _F = Buf(_n * 8L); S.WriteReal(_F, f, _op);   // applied in the operator, before the transverse transform back
            }
            if (p.RotationalKernelFreq != null)
            {
                _rot = p.Vector ? 2 : 1; _nrot = p.Vector ? 3 : 1; _m = p.RotationalKernelFreq.Length;
                _fftRot = new GpuFft(s, _m, _nrot * _M, allowVendor, _op);
                _Q = Buf((long)_nrot * _M * _m * (long)ob);
                _Kr = Buf(_m * (long)ob); S.WriteComplex(_Kr, p.RotationalKernelFreq, _op);
            }
            else { _Q = _Cr; _m = 1; }
            if (p.Uppe != null) { _Up = Buf(8L * _block); S.WriteReal(_Up, Natural(p.Uppe, _M), Single); }   // applied to the rate, in the state's precision
            _P = Buf(8L * _block); _D = Buf(8L * _block);
            _rowPeaks = new double[_M];
            if (p.Responses != null)
            {
                _user = UserResponseKernel.Prepare(s, p.Responses, _op);
                _U = Buf(16L * _block);
                _tn = Buf(_n * 8L); S.WriteReal(_tn, Natural(p.Time), _op);
                _Fl = p.Responses.UsesFluence ? Buf(8L * _block) : _P;
                _px = Buf(8L * _M); S.WriteReal(_px, p.PointX, _op);
                _py = Buf(8L * _M); S.WriteReal(_py, p.PointY, _op);
                _pa = Buf(8L * _M); S.WriteReal(_pa, p.PointWeights, _op);
                _dtResp = p.Time.Length > 1 ? p.Time[1] - p.Time[0] : 0;
                _lambda0 = 2 * Math.PI * UltrafastEngine.Numerics.PhysicalConstants.SpeedOfLightMPerS / p.ResponseOmega0;
            }
            else _U = _Cr;
            if (p.Plasma != null || p.Populations != null)
            {
                _plRefGroups = Math.Min(_block, C.MaxGroups);
                _plRefPart = Buf(8L * _plRefGroups); _plRef = Buf(16L); S.WriteReal(_plRef, new double[2], _op);
            }
            if (p.Populations != null)
            {
                if (p.Responses == null) _U = Buf(16L * _block);
                _pop = new string[p.Populations.Length]; _popRes = new GpuBuffer[_pop.Length]; _popHost = new double[_pop.Length][];
                for (int j = 0; j < _pop.Length; j++)
                {
                    _pop[j] = PopulationKernel.Prepare(s, p.Populations[j]);
                    _popHost[j] = new double[_M * p.Populations[j].Stride];
                    _popRes[j] = Buf(8L * _popHost[j].Length);
                }
                _popTime = Buf(8L * _n); S.WriteReal(_popTime, p.Time, _op);
                _popX = Buf(8L * _M); S.WriteReal(_popX, p.PointX, _op);
                _popY = Buf(8L * _M); S.WriteReal(_popY, p.PointY, _op);
            }
            if (p.Plasma != null)
            {
                _pl = p.Plasma;
                if (p.Responses == null && p.Populations == null) _U = Buf(16L * _block);
                _plDt = p.Time.Length > 1 ? p.Time[1] - p.Time[0] : 0;   // as ResponseContext: T[1] - T[0]
                int K = Math.Max(1, _pl.Channels);
                // single and mixed: densities in units of the largest one (rho^2 and W rho overflow float), with the energy, Drude, recombination and
                // drift coefficients multiplied by it; the rate of every channel from the ln table
                _plScale = 1;
                if (_op)
                {
                    double top = _pl.InitialDensityM3;
                    for (int k = 0; k < _pl.Channels; k++) top = Math.Max(top, _pl.DensityM3[k]);
                    if (top > 0) _plScale = top;
                }
                _plI = Buf(8L * _block); _plW = Buf(8L * K * _block);
                _plTab = Buf(Math.Max(1, _pl.LnRate.Length) * 8L); if (_pl.LnRate.Length > 0) S.WriteReal(_plTab, _pl.LnRate, _op);
                _plPrm = Buf(8L * _pl.RateParameters.Length); if (!_op) S.Write(_plPrm, _pl.RateParameters);
                var dens = new double[K]; var en = new double[K];
                for (int k = 0; k < _pl.Channels; k++) { dens[k] = _pl.DensityM3[k] / _plScale; en[k] = _pl.EnergyJ[k] * _plScale; }
                _plDens = Buf(K * 8L); S.WriteReal(_plDens, dens, _op);
                _plEnergy = Buf(K * 8L); S.WriteReal(_plEnergy, en, _op);
                _plIon = Buf(16L * K * _M);
                _plPeak = Buf(8L * _M); S.WriteReal(_plPeak, new double[_M], _op);
                if (_pl.DriftLnF != null) { _plLnF = Buf(_pl.DriftLnF.Length * 8L); S.WriteReal(_plLnF, _pl.DriftLnF, _op); _plDef = Buf(8L * K * _block); }
                if (_pl.FrequencyResolved)
                {
                    _plD = Buf(16L * _block); _plP = Buf(16L * Len);
                    _plS = Buf(_n * 16L); S.WriteComplex(_plS, Natural(_pl.SpectralRate, 1), _op);
                    if (_pl.Holes) { _plDh = Buf(16L * _block); _plSh = Buf(_n * 16L); S.WriteComplex(_plSh, Natural(_pl.HoleSpectralRate, 1), _op); }
                }
                _plExt = _pl.UsesExtensions;
                if (_plExt)
                {
                    int size = _pl.StateSize;
                    var c = new[] { _plDt, _pl.Drude, _pl.OmegaTauC, _pl.K0, _pl.Sigma, _pl.UMean, _pl.RecombinationRatePerS, _pl.RecombinationBetaM3PerS,
                        _pl.AttachmentRatePerS, _pl.IonIonRecombinationM3PerS, _pl.ElectronTrappingRatePerS, _pl.HoleTrappingRatePerS, _pl.HoleDrude,
                        _pl.HoleOmegaTauC, _pl.DriftCoefficient, _pl.LatticeK, _pl.BirthK, _pl.ElectronPhononTimeS, _pl.AvalancheShare, _pl.HeatingPerElectron };
                    _plC = Buf(8L * c.Length); S.Write(_plC, c);
                    var ch = new double[3 * K];
                    for (int k = 0; k < _pl.Channels; k++) { ch[3 * k] = _pl.DensityM3[k]; ch[3 * k + 1] = _pl.EnergyJ[k]; ch[3 * k + 2] = _pl.Parent[k]; }
                    _plCh = Buf(8L * ch.Length); S.Write(_plCh, ch);
                    var init = new double[_M * size];
                    for (int m = 0; m < _M; m++)
                    {
                        init[m * size] = _pl.InitialDensityM3; init[m * size + 1] = _pl.InitialNegativeIonDensityM3; init[m * size + 2] = _pl.InitialHoleDensityM3;
                        if (_pl.HotElectrons) init[m * size + 3] = 1.5 * 1.380649e-23 * _pl.LatticeK * _pl.InitialDensityM3;
                    }
                    _plInit = Buf(8L * init.Length); S.Write(_plInit, init);
                    _plEnds = Buf(8L * init.Length); _plEndsHost = _pl.Persist ? new double[init.Length] : null;
                    var tally = new double[_M * (4 + _pl.Channels)];
                    if (_pl.HotElectrons) { _plHeatHost = new double[2 * _M]; _plHeat = Buf(16L * _M); }
                    if (_pl.Populations != null)
                    {
                        var pops = _pl.Populations;
                        int P = pops.Sum(q => q.States.Length), record = 3 + P;
                        _cplRk4 = PopulationKernel.PrepareCoupled(s, pops, 1 + _pl.Channels + (_pl.Ions || _pl.Holes ? 1 : 0) + (_pl.HotElectrons ? 2 : 0));
                        _cplRec = Buf(8L * record * _block); _cplErr = Buf(8L * _M); _cplErrHost = new double[_M];
                        _cpl = new string[pops.Length]; _cplRes = new GpuBuffer[pops.Length]; _cplHost = new double[pops.Length][];
                        for (int j = 0, at = 0; j < pops.Length; at += pops[j++].States.Length)
                        {
                            _cpl[j] = PopulationKernel.Prepare(s, pops[j], record, at);
                            _cplHost[j] = new double[_M * pops[j].Stride];
                            _cplRes[j] = Buf(8L * _cplHost[j].Length);
                        }
                        _popTime = Buf(8L * _n); S.WriteReal(_popTime, p.Time, _op);
                        _popX = Buf(8L * _M); S.WriteReal(_popX, p.PointX, _op);
                        _popY = Buf(8L * _M); S.WriteReal(_popY, p.PointY, _op);
                    }
                    _plTally = Buf(8L * tally.Length); S.Write(_plTally, tally);
                }
            }
            if (p.CubicAnisotropy != 0 && p.Vector) { _Cu = Buf(6 * 8L); S.WriteReal(_Cu, p.CubicAxes, _op); } else _Cu = _Cr;
            if (p.PointN2Scale != null) { _Ns = Buf(8L * _M); S.WriteReal(_Ns, p.PointN2Scale, _op); } else _Ns = _Cr;   // in the operator's precision
            if (_mixed) { _Sf = Buf(Len * 8L); _Rf = Buf(Len * 8L); _PartOp = Buf(PartHost.Length * 8L); }   // float copies of the state and the rate; float partials
            else _PartOp = Part;
        }

        public static long MemoryNeeded(SpatialDeviceSpec p)
        {
            long block = (long)p.M * p.N, len = block * (p.Vector ? 2 : 1);
            long nsig = p.Vector && p.RamanAnisoFreq != null ? 5 : 1;
            long rot = p.RotationalKernelFreq == null ? 0 : (long)p.RotationalKernelFreq.Length * ((p.Vector ? 3 : 1) * 2L * p.M + 1);
            long user = p.Responses == null ? 0 : block;
            long plasma = 0;
            if (p.Plasma != null)
            {
                long K = Math.Max(1, p.Plasma.Channels);
                plasma = 8L * (block + K * block + p.Plasma.LnRate.Length + p.Plasma.RateParameters.Length + 2 * K + 2 * K * p.M + p.M)
                       + (p.Responses == null ? 16L * block : 0)
                       + (p.Plasma.DriftLnF != null ? 8L * (p.Plasma.DriftLnF.Length + K * block) : 0)
                       + (p.Plasma.FrequencyResolved ? 16L * (block + len + p.N) : 0)
                       + (p.Plasma.UsesExtensions ? 8L * (2L * p.M * p.Plasma.StateSize + (long)p.M * (6 + K) + 3 * K + 32)
                                                  + (p.Plasma.Holes && p.Plasma.FrequencyResolved ? 16L * (block + p.N) : 0) : 0);
            }
            if (p.Populations != null)
                plasma += (p.Responses == null && p.Plasma == null ? 16L * block : 0) + 8L * (p.N + 2L * p.M + 4096) + p.Populations.Sum(q => 8L * p.M * q.Stride);
            if (p.Plasma?.Populations != null)
                plasma += 8L * (block * (3 + p.Plasma.Populations.Sum(q => q.States.Length)) + p.N + 3L * p.M + 4096) + p.Plasma.Populations.Sum(q => 8L * p.M * q.Stride);
            return 16L * (len * 17 + nsig * block * 2 + rot + user) + 8L * (3 * block + (long)p.M * p.M + user + 4L * p.M + p.N) + plasma + (p.SpectrumWeight != null ? 8L * p.N : 0);
        }

        protected override void Prepare(Complex[] a0)
        {
            _p.CheckInitialState?.Invoke(a0);
            if (_op && (_p.N4 != 0 || _p.N6 != 0))   // as EnvelopeStepper.Prepare
            {
                double i = _p.EntryPeakIntensityWPerM2(a0);
                if (!(i > 0) || double.IsInfinity(i)) i = 1;
                _invI = 1.0 / i; _h4 = _p.N4 * i * i; _h6 = _p.N6 * i * i * i;
            }
        }

        protected override double Nonlinear(GpuBuffer state, double z, GpuBuffer rate, bool wantPeak)
        {
            if (_op) return NonlinearReduced(state, z, rate, wantPeak);
            _tr.ToSpace(state, _X);
            if (_Wi != null) S.Launch("uf_scale_real", GLen, _X, _Wi, _n, Len);
            _fftRows.Transform(_X, -1, true);                                   // E(x, t)
            if (_raman > 0)
            {
                S.Launch("uf_sp_raman_in", C.Groups(_block), _X, _block, _p.Vector ? 1 : 0, _nsig, _Cr);
                _fftRaman.Transform(_Cr, +1, false);
                S.Launch("uf_sp_raman_mul", C.Groups((long)_block * _nsig), _Cr, _K, _Kb, _n, _block, _nsig);
                _fftRaman.Transform(_Cr, -1, true);
            }
            if (_rot > 0)
            {
                // orientational response: zero-padded linear convolution of every transverse point's row (centred time)
                S.Launch("uf_rot_in", C.Groups((long)_M * _m), _X, _n, _M, _block, _p.Vector ? 0 : 1, 1.0, _m, _Q);
                _fftRot.Transform(_Q, -1, false);
                S.Launch("uf_rot_mul", C.Groups((long)_m * _nrot * _M), _Q, _Kr, _m, _nrot * _M);
                _fftRot.Transform(_Q, +1, true);
            }
            if (_user != null)
            {
                // extra time-domain responses per transverse point (SpatialEnvelopeProblem.Nonlinear: intensities |E|^2, Aeff = the point's weight)
                int sc = _p.Vector ? 0 : 1;
                bool useF = _p.Responses.UsesFluence;
                if (useF) S.Launch("uf_fluence", Math.Min(_M, C.MaxGroups), _X, _n, _M, _block, sc, 1.0, _dtResp, _Fl);
                double tArr = _p.TArrivalAtStart + _p.ElementCarrierGroupDelay * (z / _p.LengthM);
                S.Launch(_user, C.Groups(_block), _X, _n, _M, _block, sc, 1.0, _tn, tArr, z, _p.LengthM, _p.ResponseOmega0, _lambda0, 0.0,
                    _px, _py, _pa, 1, 1.0, _Fl, useF ? 1 : 0, _U);
            }
            bool disp = false;
            if (_pl == null && _pop != null) Reference();
            if (_pl != null)
            {
                // the plasma term (SpatialEnvelopeProblem.Nonlinear -> PlasmaResponse.Run at every transverse point): rates in parallel over
                // (point, sample), then one density scan per point in time order
                int K = _pl.Channels, drift = _plLnF != null ? 1 : 0;
                Reference();
                if (_pl.Persist) S.Write(_plInit, _pl.PersistInitial(z));
                S.Launch("uf_sp_plasma_rate", C.Groups(_block), _X, _block, _p.Vector ? 1 : 0, 1.0, K, _plPrm, _plTab, PlasmaDeviceSpec.TableN, PlasmaDeviceSpec.LnIMin, _pl.DLnI,
                    _plI, _plW, drift, _plLnF ?? _plTab, BirthPhase.TableN, BirthPhase.DLnI, _plDef ?? _plW);
                if (_cplRk4 != null)
                {
                    double tArr = _p.TArrivalAtStart + _p.ElementCarrierGroupDelay * (z / _p.LengthM);
                    double k0r = _p.ResponseOmega0 / UltrafastEngine.Numerics.PhysicalConstants.SpeedOfLightMPerS;
                    S.Launch(_cplRk4, C.Groups(_M), _plI, _plW, _n, _M, K, _plC, _plCh, _pl.Avalanche ? 1 : 0, _pl.Absorption ? 1 : 0, _pl.FrequencyResolved ? 1 : 0,
                        _user != null ? 1 : 0, drift, _pl.Ions ? 1 : 0, _pl.Holes ? 1 : 0, _pl.HotElectrons ? 1 : 0, _U, _plD ?? _U, _plDh ?? _U,
                        _plInit, _plEnds, _plTally, _plHeat ?? _plEnds, _plDef ?? _plW, _plRef, _plPrm, _plTab, PlasmaDeviceSpec.TableN, PlasmaDeviceSpec.LnIMin, _pl.DLnI,
                        _popTime, tArr, z, _p.ResponseOmega0, k0r, _popX, _popY, _cplRec, _cplErr);
                    S.Read(_cplErr, _cplErrHost, 0, _M);
                    foreach (var e in _cplErrHost) if (e != 0) throw new GpuException("population: a rate is not a finite number");
                    // the populations' index is added after the plasma term (frequency-resolved: U holds the rest of the index)
                    for (int j = 0; j < _cpl.Length; j++)
                    {
                        var q = _pl.Populations[j];
                        S.Launch(_cpl[j], C.Groups(_M), _X, _n, _M, _p.Vector ? 1 : 0, _popTime, tArr, _plDt, z, _p.ResponseOmega0, k0r, q.N0, _popX, _popY, _plRef, 1, _U, _cplRes[j], _cplRec);
                        Book(q, _cplRes[j], _cplHost[j], z);
                    }
                    if (_pl.HotElectrons) { S.Read(_plHeat, _plHeatHost, 0, _plHeatHost.Length); _pl.ReportHeat(z, _plHeatHost); }
                }
                else if (_plExt && _pl.Rk4)
                {
                    S.Launch("uf_sp_plasma_rk4", C.Groups(_M), _plI, _plW, _n, _M, K, _plC, _plCh, _pl.Avalanche ? 1 : 0, _pl.Absorption ? 1 : 0, _pl.FrequencyResolved ? 1 : 0,
                        _user != null ? 1 : 0, drift, _pl.Ions ? 1 : 0, _pl.Holes ? 1 : 0, _pl.HotElectrons ? 1 : 0, _U, _plD ?? _U, _plDh ?? _U,
                        _plInit, _plEnds, _plTally, _plHeat ?? _plEnds, _plDef ?? _plW, _plRef, _plPrm, _plTab, PlasmaDeviceSpec.TableN, PlasmaDeviceSpec.LnIMin, _pl.DLnI);
                    if (_pl.Persist) { S.Read(_plEnds, _plEndsHost, 0, _plEndsHost.Length); _pl.PersistRecord(z, _plEndsHost); }
                    if (_pl.HotElectrons) { S.Read(_plHeat, _plHeatHost, 0, _plHeatHost.Length); _pl.ReportHeat(z, _plHeatHost); }
                }
                else if (_plExt)
                {
                    S.Launch("uf_sp_plasma_ext", C.Groups(_M), _plI, _plW, _n, _M, K, _plC, _plCh, _pl.Avalanche ? 1 : 0, _pl.Absorption ? 1 : 0, _pl.FrequencyResolved ? 1 : 0,
                        _user != null ? 1 : 0, drift, _pl.Exponential ? 1 : 0, _pl.Ions ? 1 : 0, _pl.Holes ? 1 : 0, _U, _plD ?? _U, _plDh ?? _U,
                        _plInit, _plEnds, _plTally, _plDef ?? _plW, _plRef);
                    if (_pl.Persist) { S.Read(_plEnds, _plEndsHost, 0, _plEndsHost.Length); _pl.PersistRecord(z, _plEndsHost); }
                }
                else
                    S.Launch("uf_sp_plasma_scan", C.Groups(_M), _plI, _plW, _n, _M, K, _plDens, _plEnergy, _plDt, _pl.Drude, _pl.OmegaTauC, _pl.K0, _pl.Sigma, _pl.UMean,
                        _pl.Avalanche ? 1 : 0, _pl.Absorption ? 1 : 0, _pl.RecombinationRatePerS, _pl.RecombinationBetaM3PerS, _pl.InitialDensityM3,
                        _pl.FrequencyResolved ? 1 : 0, _U, _user != null ? 1 : 0, _plD ?? _U, _plIon, _plPeak, drift, _plDef ?? _plW, _pl.DriftCoefficient, _pl.Exponential ? 1 : 0, _plRef);
                disp = _pl.FrequencyResolved;
            }
            if (_pop != null) Populations(z);
            double cc = _p.Vector ? _p.N2 * (1 - _p.RamanFraction) * (1 - _p.CubicAnisotropy) / 3.0 : 0.0;
            S.Launch("uf_sp_kerr", C.Groups(_block), _X, _Cr, _block, _p.Vector ? 1 : 0, _raman, _p.K0, _p.N2, _p.RamanFraction, _p.DTime, cc, _Y, _P, _D,
                _Q, _rot, _m, _n, _M, _U, _user != null || _pl != null || _pop != null ? 1 : 0,
                _p.CubicAnisotropy, _p.Vector && _p.CubicAnisotropy != 0 ? _p.K0 * _p.N2 * (1 - _p.RamanFraction) * _p.CubicAnisotropy : 0.0, _Cu,
                disp ? _plD : _U, disp ? (_plDh != null ? 2 : 1) : 0, _Ns, _p.PointN2Scale != null ? 1 : 0, _invSat, _h4, _h6, _invI, _plDh ?? _Cr);
            if (wantPeak) S.Launch("uf_rowpeak", Math.Min(_M, C.MaxGroups), _P, _D, _n, _M, Part);
            _fftRows.Transform(_Y, +1, false);
            if (_F != null) S.Launch("uf_scale_real", GLen, _Y, _F, _n, Len);
            if (disp)
            {
                // frequency-resolved Drude index: rate += i (omega / c) R(omega) FFT(Dd E) per point and component (DispersiveResponses.AddRate)
                S.Launch("uf_sp_plasma_dprod", GLen, _X, _plD, _block, Len, _plP);
                _fftRows.Transform(_plP, +1, false);
                S.Launch("uf_plasma_dadd", GLen, _Y, _plP, _plS, _n, Len);
                if (_plDh != null)
                {
                    S.Launch("uf_sp_plasma_dprod", GLen, _X, _plDh, _block, Len, _plP);
                    _fftRows.Transform(_plP, +1, false);
                    S.Launch("uf_plasma_dadd", GLen, _Y, _plP, _plSh, _n, Len);
                }
            }
            _tr.ToK(_Y, rate);
            if (_Up != null) S.Launch("uf_scale_real_mod", GLen, rate, _Up, _block, Len);
            if (!wantPeak) return double.NaN;
            S.Read(Part, _rowPeaks, 0, _M);
            double pk = 0;
            for (int m = 0; m < _M; m++) pk = Math.Max(pk, _rowPeaks[m]);
            return _p.K0 * pk;
        }

        /// <summary>The operator in single precision (mixed and single): the kernels of the double path from the single-precision program;
        /// with mixed the state is converted on the way in and the rate on the way out.</summary>
        private double NonlinearReduced(GpuBuffer state, double z, GpuBuffer rate, bool wantPeak)
        {
            const string f = Kernels.SingleSuffix;
            GpuBuffer src = state, Rt = rate;
            if (_mixed) { S.Launch("uf_d2f", GLen, state, _Sf, Len); src = _Sf; Rt = _Rf; }
            _tr.ToSpace(src, _X);
            if (_Wi != null) S.Launch("uf_scale_real" + f, GLen, _X, _Wi, _n, Len);
            _fftRows.Transform(_X, -1, true);                                   // E(x, t)
            if (_raman > 0)
            {
                S.Launch("uf_sp_raman_in" + f, C.Groups(_block), _X, _block, _p.Vector ? 1 : 0, _nsig, _Cr);
                _fftRaman.Transform(_Cr, +1, false);
                S.Launch("uf_sp_raman_mul" + f, C.Groups((long)_block * _nsig), _Cr, _K, _Kb, _n, _block, _nsig);
                _fftRaman.Transform(_Cr, -1, true);
            }
            if (_rot > 0)
            {
                S.Launch("uf_rot_in" + f, C.Groups((long)_M * _m), _X, _n, _M, _block, _p.Vector ? 0 : 1, 1f, _m, _Q);
                _fftRot.Transform(_Q, -1, false);
                S.Launch("uf_rot_mul" + f, C.Groups((long)_m * _nrot * _M), _Q, _Kr, _m, _nrot * _M);
                _fftRot.Transform(_Q, +1, true);
            }
            if (_user != null)
            {
                int sc = _p.Vector ? 0 : 1;
                bool useF = _p.Responses.UsesFluence;
                if (useF) S.Launch("uf_fluence" + f, Math.Min(_M, C.MaxGroups), _X, _n, _M, _block, sc, 1f, (float)_dtResp, _Fl);
                double tArr = _p.TArrivalAtStart + _p.ElementCarrierGroupDelay * (z / _p.LengthM);
                S.Launch(_user, C.Groups(_block), _X, _n, _M, _block, sc, 1f, _tn, (float)tArr, (float)z, (float)_p.LengthM, (float)_p.ResponseOmega0, (float)_lambda0, 0f,
                    _px, _py, _pa, 1, 1f, _Fl, useF ? 1 : 0, _U);
            }
            bool disp = false;
            if (_pl != null)
            {
                int K = _pl.Channels, drift = _plLnF != null ? 1 : 0;
                S.Launch("uf_sp_maxI1" + f, _plRefGroups, _X, _block, _p.Vector ? 1 : 0, _plRefGroups, _plRefPart);
                S.Launch("uf_sp_maxI2" + f, 1, _plRefPart, _plRefGroups, _plRef);
                S.Launch("uf_sp_plasma_rate" + f, C.Groups(_block), _X, _block, _p.Vector ? 1 : 0, 1.0f, K, _plPrm, _plTab, PlasmaDeviceSpec.TableN, (float)PlasmaDeviceSpec.LnIMin, (float)_pl.DLnI,
                    _plI, _plW, drift, _plLnF ?? _plTab, BirthPhase.TableN, (float)BirthPhase.DLnI, _plDef ?? _plW);
                S.Launch("uf_sp_plasma_scan" + f, C.Groups(_M), _plI, _plW, _n, _M, K, _plDens, _plEnergy, (float)_plDt, (float)(_pl.Drude * _plScale), (float)_pl.OmegaTauC, (float)_pl.K0,
                    (float)_pl.Sigma, (float)_pl.UMean, _pl.Avalanche ? 1 : 0, _pl.Absorption ? 1 : 0, (float)_pl.RecombinationRatePerS, (float)(_pl.RecombinationBetaM3PerS * _plScale),
                    (float)(_pl.InitialDensityM3 / _plScale), _pl.FrequencyResolved ? 1 : 0, _U, _user != null ? 1 : 0, _plD ?? _U, _plIon, _plPeak, drift, _plDef ?? _plW,
                    (float)(_pl.DriftCoefficient * _plScale), _pl.Exponential ? 1 : 0, _plRef);
                disp = _pl.FrequencyResolved;
            }
            double cc = _p.Vector ? _p.N2 * (1 - _p.RamanFraction) * (1 - _p.CubicAnisotropy) / 3.0 : 0.0;
            bool cubic = _p.Vector && _p.CubicAnisotropy != 0;
            S.Launch("uf_sp_kerr" + f, C.Groups(_block), _X, _Cr, _block, _p.Vector ? 1 : 0, _raman, (float)_p.K0, (float)_p.N2, (float)_p.RamanFraction, (float)_p.DTime, (float)cc, _Y, _P, _D,
                _rot > 0 ? _Q : _Cr, _rot, _m, _n, _M, _user != null || _pl != null ? _U : _Cr, _user != null || _pl != null ? 1 : 0,
                (float)_p.CubicAnisotropy, cubic ? (float)(_p.K0 * _p.N2 * (1 - _p.RamanFraction) * _p.CubicAnisotropy) : 0f, _Cu,
                disp ? _plD : _Cr, disp ? 1 : 0, _Ns, _p.PointN2Scale != null ? 1 : 0, (float)_invSat, (float)_h4, (float)_h6, (float)_invI, _Cr);
            if (wantPeak) S.Launch("uf_rowpeak" + f, Math.Min(_M, C.MaxGroups), _P, _D, _n, _M, _PartOp);
            _fftRows.Transform(_Y, +1, false);
            if (_F != null) S.Launch("uf_scale_real" + f, GLen, _Y, _F, _n, Len);
            if (disp)
            {
                S.Launch("uf_sp_plasma_dprod" + f, GLen, _X, _plD, _block, Len, _plP);
                _fftRows.Transform(_plP, +1, false);
                S.Launch("uf_plasma_dadd" + f, GLen, _Y, _plP, _plS, _n, Len);
            }
            _tr.ToK(_Y, Rt);
            if (_mixed) S.Launch("uf_f2d", GLen, _Rf, rate, Len);
            if (_Up != null) S.Launch(K("uf_scale_real_mod"), GLen, rate, _Up, _block, Len);
            if (!wantPeak) return double.NaN;
            S.ReadReal(_PartOp, _rowPeaks, 0, _M, true, 0);
            double pk = 0;
            for (int m = 0; m < _M; m++) pk = Math.Max(pk, _rowPeaks[m]);
            return _p.K0 * pk;
        }

        private void Reference()
        {
            S.Launch("uf_sp_maxI1", _plRefGroups, _X, _block, _p.Vector ? 1 : 0, _plRefGroups, _plRefPart);
            S.Launch("uf_sp_maxI2", 1, _plRefPart, _plRefGroups, _plRef);
        }

        /// <summary>The uncoupled populations at every transverse point: their index is added to U, their tallies are booked every evaluation
        /// (as the CPU does per call). A non-finite value goes to the CPU, which raises the error.</summary>
        private void Populations(double z)
        {
            double tArr = _p.TArrivalAtStart + _p.ElementCarrierGroupDelay * (z / _p.LengthM), dt = _p.Time.Length > 1 ? _p.Time[1] - _p.Time[0] : 0;
            double k0 = _p.ResponseOmega0 / UltrafastEngine.Numerics.PhysicalConstants.SpeedOfLightMPerS;
            bool accumulate = _user != null || _pl != null;
            for (int j = 0; j < _pop.Length; j++)
            {
                var p = _p.Populations[j];
                S.Launch(_pop[j], C.Groups(_M), _X, _n, _M, _p.Vector ? 1 : 0, _popTime, tArr, dt, z, _p.ResponseOmega0, k0, p.N0, _popX, _popY, _plRef,
                    accumulate || j > 0 ? 1 : 0, _U, _popRes[j]);
                Book(p, _popRes[j], _popHost[j], z);
            }
        }

        private void Book(PopulationDeviceSpec p, GpuBuffer res, double[] r, double z)
        {
            S.Read(res, r, 0, r.Length);
            for (int m = 0; m < _M; m++)
                if (r[m * p.Stride + 8] != 0) throw new GpuException("population: a rate or output expression is not a finite number");
            p.Report(z, r);
        }

        public override void Dispose()
        {
            if (_pl != null && _plExt && _plTally != null && _pl.ReportTallies != null)
            {
                try
                {
                    int K = _pl.Channels, stride = 4 + K;
                    var t = new double[_M * stride]; var peakI = new double[2];
                    S.Read(_plTally, t, 0, t.Length); S.ReadReal(_plRef, peakI, 0, 2, _op, 0);
                    var tally = new SpatialPlasmaTally { M = _M, Channels = K, PeakRho = new double[_M], PeakNegative = new double[_M], PeakHole = new double[_M], PeakTe = new double[_M], Ionised = new double[_M * K], PeakIntensity = peakI[1] };
                    for (int m = 0; m < _M; m++)
                    {
                        tally.PeakRho[m] = t[m * stride]; tally.PeakNegative[m] = t[m * stride + 1]; tally.PeakHole[m] = t[m * stride + 2];
                        tally.PeakTe[m] = t[m * stride + 3];
                        Array.Copy(t, m * stride + 4, tally.Ionised, m * K, K);
                    }
                    _pl.ReportTallies(tally);
                }
                catch (GpuException) { }
            }
            else if (_pl != null && _plPeak != null && _pl.ReportPeakDensity != null)
            {
                try { var pk = new double[_M]; S.ReadReal(_plPeak, pk, 0, _M, _op, 0); double mx = 0; foreach (var v in pk) mx = Math.Max(mx, v); _pl.ReportPeakDensity(mx * _plScale); } catch (GpuException) { }
            }
            _fftRows?.Dispose(); _fftRaman?.Dispose(); _fftRot?.Dispose(); _tr?.Dispose();
            base.Dispose();
        }
    }
}
