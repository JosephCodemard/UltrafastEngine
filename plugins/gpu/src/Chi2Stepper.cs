// Chi2Stepper.cs -- chi(2) coupled-wave propagation (Crystals.Chi2Problem, 1-D model) on a device: SHG and three-wave mixing
// (SFG, DFG, OPA) with optional chi(3) SPM / XPM and self-steepening, the same interaction-picture steppers as the CPU (DeviceStepper),
// QPM domain walls as stepper breakpoints. The coupling g0 and e^{i phi} at each z come from Chi2Problem.CouplingAt on the host,
// so they are the CPU's values bit for bit. Spatial chi(2) models stay on the CPU. compute.precision mixed / single: the operator
// (and with single the state and the linear step) from the single-precision program (DevicePrecision).
//
// Classes: Chi2Stepper (MemoryNeeded(spec), Precision)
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

        /// <summary>True when the operator runs in single precision with the state in double (compute.precision mixed).</summary>
        public bool Mixed => _mixed;
        /// <summary>The arithmetic this stepper runs (Double when reduced precision was asked on a grid the built-in FFT cannot take).</summary>
        public DevicePrecision Precision => Single ? DevicePrecision.Single : _mixed ? DevicePrecision.Mixed : DevicePrecision.Double;

        public Chi2Stepper(GpuStream s, Chi2DeviceSpec p, bool allowVendorFft = true, bool mixed = false)
            : this(s, p, allowVendorFft, mixed ? DevicePrecision.Mixed : DevicePrecision.Double) { }

        public Chi2Stepper(GpuStream s, Chi2DeviceSpec p, bool allowVendorFft, DevicePrecision precision)
            : base(s, p.K, p.N, p.LinearRate, p.LengthM, s.Context.Groups(p.N) + 4, precision == DevicePrecision.Single && GpuFft.BuiltInSupports(p.N))
        {
            _op = precision != DevicePrecision.Double && GpuFft.BuiltInSupports(p.N);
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
        }

        public static long MemoryNeeded(Chi2DeviceSpec p) => 16L * p.K * p.N * 16 + 8L * p.K * p.N;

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
                _fft.Transform(rate, +1, false);
            }
            if (_St != null) S.Launch(K("uf_scale_real_mod"), GLen, rate, _St, Len, Len);
            if (!wantPeak) return double.NaN;
            S.ReadReal(_PartOp, PartHost, 0, _gN, _op, 0);
            double pk = 0;
            for (int g = 0; g < _gN; g++) pk = Math.Max(pk, PartHost[g]);
            return Math.Max(pk, 1e-30);                         // as Chi2Problem.Nonlinear
        }

        public override void Dispose()
        {
            _fft?.Dispose(); if (_mixed) _fftOp?.Dispose();
            base.Dispose();
        }
    }
}
