// Chi2Stepper.cs -- chi(2) coupled-wave propagation (Crystals.Chi2Problem, 1-D model) on a device: SHG and three-wave mixing
// (SFG, DFG, OPA) with optional chi(3) SPM / XPM, self-steepening and photo-ionisation with its plasma, the same interaction-picture
// steppers as the CPU (DeviceStepper), QPM domain walls as stepper breakpoints. The coupling g0 and e^{i phi} at each z come from
// Chi2Problem.CouplingAt on the host, so they are the CPU's values bit for bit. The plasma term (Crystals.Chi2PlasmaDeviceSpec): the
// rate of every field in closed form, the density history of each field by one work-item, the Drude index and the loss on every field
// at its own carrier (kernels uf_chi2_plasma_*; double only). Spatial chi(2) models stay on the CPU. compute.precision mixed / single:
// the operator (and with single the state and the linear step) from the single-precision program (DevicePrecision); with a plasma the
// element runs in double.
//
// Classes: Chi2Stepper (MemoryNeeded(spec), SupportsReduced(spec), Precision)
using System;
using UltrafastEngine.Crystals;
using UltrafastEngine.Numerics;

namespace UltrafastEngine.Plugins.Gpu
{
    public sealed class Chi2Stepper : DeviceStepper
    {
        private readonly Chi2DeviceSpec _p;
        private readonly int _n, _K, _gN;
        private readonly GpuFft _fft, _fftOp;
        private readonly GpuBuffer _T, _xf, _xa, _St;
        private readonly double[] _ka;
        private readonly bool _op, _mixed;          // operator in single precision; with the state in double (mixed)
        private readonly GpuBuffer _Tf, _Rf, _PartOp;
        // plasma: parameters, intensity and rate per field, total intensity, density and loss sums, peak density, per-group peaks
        private readonly Chi2PlasmaDeviceSpec _pl;
        private readonly GpuBuffer _plPrm, _plI, _plW, _plIt, _plRho, _plLoss, _plPeak, _plPart;
        private readonly double[] _plPartHost;

        /// <summary>True when the operator runs in single precision with the state in double (compute.precision mixed).</summary>
        public bool Mixed => _mixed;
        /// <summary>The arithmetic this stepper runs (Double when reduced precision was asked on a grid the built-in FFT cannot take, or with a plasma).</summary>
        public DevicePrecision Precision => Single ? DevicePrecision.Single : _mixed ? DevicePrecision.Mixed : DevicePrecision.Double;

        /// <summary>Whether <paramref name="p"/> can run in reduced (mixed or single) precision: not with a plasma (its kernels exist in double only),
        /// and on a power-of-two grid (the built-in FFT).</summary>
        public static bool SupportsReduced(Chi2DeviceSpec p) => p.Plasma == null && GpuFft.BuiltInSupports(p.N);

        public Chi2Stepper(GpuStream s, Chi2DeviceSpec p, bool allowVendorFft = true, bool mixed = false)
            : this(s, p, allowVendorFft, mixed ? DevicePrecision.Mixed : DevicePrecision.Double) { }

        public Chi2Stepper(GpuStream s, Chi2DeviceSpec p, bool allowVendorFft, DevicePrecision precision)
            : base(s, p.K, p.N, p.LinearRate, p.LengthM, s.Context.Groups(p.N) + 4, precision == DevicePrecision.Single && SupportsReduced(p))
        {
            _op = precision != DevicePrecision.Double && SupportsReduced(p);
            _mixed = _op && !Single;
            if (_op) C.EnsureSingle();
            _p = p; _n = p.N; _K = p.K;
            _fft = new GpuFft(s, _n, _K, allowVendorFft && !Single, Single);
            _fftOp = _mixed ? new GpuFft(s, _n, _K, false, true) : _fft;
            if (_mixed) { _Tf = Buf(8L * p.K * p.N); _Rf = Buf(8L * p.K * p.N); _PartOp = Buf(PartHost.Length * 8L); }
            else _PartOp = Part;
            _T = Buf(Len * (long)Eb);
            _xf = Buf(8L * _K * _K); S.WriteReal(_xf, p.XpmFactor, _op);
            _xa = Buf(8L * _K * _K); S.WriteReal(_xa, p.XpmArea, _op);
            if (p.Steepening != null) { _St = Buf(8L * Len); S.WriteReal(_St, Natural(p.Steepening, _K), Single); }
            _ka = new double[3];
            for (int j = 0; j < _K; j++) _ka[j] = p.Omega0[j] / PhysicalConstants.SpeedOfLightMPerS;
            _gN = C.Groups(_n);
            if (p.Plasma != null)
            {
                _pl = p.Plasma;
                _plPrm = Buf(8L * _pl.Parameters.Length); S.Write(_plPrm, _pl.Parameters);
                _plI = Buf(8L * Len); _plW = Buf(8L * Len);
                _plIt = Buf(8L * _n); _plRho = Buf(8L * _n); _plLoss = Buf(8L * _n);
                _plPeak = Buf(8L); S.Write(_plPeak, new double[] { 0.0 });
                _plPartHost = new double[_gN];
                _plPart = Buf(8L * _gN);
            }
        }

        public static long MemoryNeeded(Chi2DeviceSpec p) => 16L * p.K * p.N * 16 + 8L * p.K * p.N
            + (p.Plasma != null ? 8L * (2L * p.K * p.N + 3L * p.N + p.Plasma.Parameters.Length + 1 + p.N) : 0);   // p.N bounds the work groups of the per-group peaks

        protected override double NextBreakpoint(double z) => _p.NextBreakpoint(z);

        protected override double Nonlinear(GpuBuffer state, double z, GpuBuffer rate, bool wantPeak)
        {
            var (g0, ep) = _p.CouplingAt(z);
            double w2 = _K > 2 ? _p.Omega0[2] : 0.0;
            if (_op)
            {
                GpuBuffer T, Rt;
                if (_mixed) { S.Launch("uf_d2f", GLen, state, _Tf, Len); T = _Tf; Rt = _Rf; }
                else { S.Copy(state, 0, _T, 0, 8L * Len); T = _T; Rt = rate; }
                _fftOp.Transform(T, -1, true);
                S.Launch("uf_chi2" + Kernels.SingleSuffix, _gN, T, _n, _K, _p.Shg ? 1 : 0, (float)g0, (float)ep.Real, (float)ep.Imaginary, (float)_p.Omega0[0], (float)_p.Omega0[1], (float)w2,
                    (float)_p.N2, (float)_ka[0], (float)_ka[1], (float)_ka[2], _xf, _xa, Rt, _PartOp, 0);
                _fftOp.Transform(Rt, +1, false);
                if (_mixed) S.Launch("uf_f2d", GLen, _Rf, rate, Len);
            }
            else
            {
                S.Copy(state, 0, _T, 0, 16L * Len);
                _fft.Transform(_T, -1, true);                      // A_j(t)
                S.Launch("uf_chi2", _gN, _T, _n, _K, _p.Shg ? 1 : 0, g0, ep.Real, ep.Imaginary, _p.Omega0[0], _p.Omega0[1], w2,
                    _p.N2, _ka[0], _ka[1], _ka[2], _xf, _xa, rate, Part, 0);
                if (_pl != null)
                {
                    // the plasma term after chi(2) and chi(3), before the transform back (Chi2Problem.Nonlinear)
                    S.Launch("uf_chi2_plasma_rate", _gN, _T, _n, _K, _plPrm, _plI, _plW, _plIt);
                    S.Launch("uf_chi2_plasma_scan", 1, _plI, _plW, _n, _K, _plPrm, _pl.DtS, _plRho, _plLoss, _plPeak);
                    S.Launch("uf_chi2_plasma_add", _gN, _T, _n, _K, _plPrm, _pl.Absorption ? 1 : 0, _plRho, _plLoss, _plIt, rate, _plPart);
                }
                _fft.Transform(rate, +1, false);
            }
            if (_St != null) S.Launch(K("uf_scale_real_mod"), GLen, rate, _St, Len, Len);
            if (!wantPeak) return double.NaN;
            S.ReadReal(_PartOp, PartHost, 0, _gN, _op, 0);
            double pk = 0;
            for (int g = 0; g < _gN; g++) pk = Math.Max(pk, PartHost[g]);
            if (_pl != null)
            {
                S.Read(_plPart, _plPartHost);
                for (int g = 0; g < _gN; g++) pk = Math.Max(pk, _plPartHost[g]);
            }
            return Math.Max(pk, 1e-30);                         // as Chi2Problem.Nonlinear
        }

        public override void Dispose()
        {
            if (_pl != null && _plPeak != null && _pl.ReportPeakDensity != null)
            {
                try { var pk = new double[1]; S.Read(_plPeak, pk); _pl.ReportPeakDensity(pk[0]); }
                catch (GpuException) { }   // a failed device: the CPU fall-back records the density itself
            }
            _fft?.Dispose(); if (_mixed) _fftOp?.Dispose();
            base.Dispose();
        }
    }
}
