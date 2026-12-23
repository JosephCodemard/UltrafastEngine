// FieldStepper.cs -- the carrier-resolved (real-field) problem FieldProblem on a device: the interaction-picture steppers of
// DeviceStepper with the nonlinear operator of FieldProblem.Nonlinear (scalar form), from the arrays of FieldDeviceSpec.
//
// Classes: FieldStepper : DeviceStepper
//   FieldStepper(stream, spec, allowVendorFft, precision)   SupportsReduced(spec)   MemoryNeeded(spec)   Precision
using System;
using System.Numerics;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;

namespace UltrafastEngine.Plugins.Gpu
{
    public sealed class FieldStepper : DeviceStepper
    {
        private readonly FieldDeviceSpec _p;
        private readonly int _n, _gN, _m;
        private readonly bool _op, _mixed;                    // operator in single precision; ... with the state in double
        private readonly GpuFft _fft, _fftRaman, _fftRot;
        private readonly GpuBuffer _T, _C, _K, _Q, _Kr, _U, _tn, _Fl, _Wan, _Fr, _Tf, _Rf, _PartOp;
        private readonly string _user;
        private double _invI = 1, _c4, _c6, _e4, _e6;

        /// <summary>Whether <paramref name="p"/> can run in mixed or single precision: not with orientational or user responses (their
        /// kernels are double only), a THz split (the low-frequency wave is below the single-precision resolution of the pump) or a
        /// grid that is not a power of two.</summary>
        public static bool SupportsReduced(FieldDeviceSpec p) => p.RotationalKernelFreq == null && p.Responses == null && !p.LowFrequency && GpuFft.BuiltInSupports(p.N);

        public FieldStepper(GpuStream s, FieldDeviceSpec p, bool allowVendorFft = true, DevicePrecision precision = DevicePrecision.Double)
            : base(s, 1, p.N, p.LinearRate, p.LengthM, 2 * s.Context.Groups(p.N) + s.Context.Groups(p.N) + 4, precision == DevicePrecision.Single && SupportsReduced(p))
        {
            _p = p; _n = p.N; _gN = C.Groups(_n);
            _op = precision != DevicePrecision.Double && SupportsReduced(p);
            _mixed = _op && !Single;
            if (_op) C.EnsureSingle();
            int ob = _op ? 8 : 16;
            _fft = new GpuFft(s, _n, 1, allowVendorFft, _op);
            _T = Buf(_n * (long)ob);
            _C = Buf(_n * (long)ob);
            if (p.RamanKernelFreq != null)
            {
                _fftRaman = new GpuFft(s, _n, 1, allowVendorFft, _op);
                _K = Buf(_n * (long)ob); S.WriteComplex(_K, Natural(p.RamanKernelFreq, 1), _op);
            }
            _Wan = Buf(_n * 8L); S.WriteReal(_Wan, Natural(p.AnalyticWeight), _op);
            _Fr = Buf(_n * 8L); S.WriteReal(_Fr, Natural(p.RateFactor), _op);
            if (p.RotationalKernelFreq != null)
            {
                _m = p.RotationalKernelFreq.Length;
                _fftRot = new GpuFft(s, _m, 1, allowVendorFft);
                _Q = Buf(_m * 16L);
                _Kr = Buf(_m * 16L); S.Write(_Kr, p.RotationalKernelFreq);   // already in the transform's own (natural) order
            }
            else _Q = _C;
            if (p.Responses != null)
            {
                _user = UserResponseKernel.PrepareField(s, p.Responses);
                _U = Buf(_n * 16L);
                _tn = Buf(_n * 8L); S.Write(_tn, Natural(p.Time));
                _Fl = p.Responses.UsesFluence ? Buf(_n * 8L) : _tn;
            }
            else _U = _C;
            if (_mixed) { _Tf = _T; _Rf = Buf(_n * 8L); _PartOp = Buf(PartHost.Length * 8L); }
            else _PartOp = Part;
            _c4 = 2.0 / 5.0 * p.N4; _c6 = 8.0 / 35.0 * p.N6; _e4 = p.N4; _e6 = p.N6;
        }

        /// <summary>Device memory this stepper needs (bytes).</summary>
        public static long MemoryNeeded(FieldDeviceSpec p)
        {
            long n = p.N, rot = p.RotationalKernelFreq?.Length ?? 0;
            return 16L * (15 * n + 5 * n + 4 * rot) + 8L * 8 * n;
        }

        /// <summary>The arithmetic this stepper runs.</summary>
        public DevicePrecision Precision => Single ? DevicePrecision.Single : _mixed ? DevicePrecision.Mixed : DevicePrecision.Double;

        protected override double AreaAt(double z) => _p.AreaAt(z);

        protected override void Prepare(Complex[] a0)
        {
            _p.CheckInitialState?.Invoke(a0);
            // single-precision operator: the powers of I are taken of I / Iref, Iref the entry peak (float overflows at I^3 above 7e12 W/m^2)
            if (_op && (_p.N4 != 0 || _p.N6 != 0))
            {
                double i = _p.EntryPeakInstantIntensity(a0);
                if (!(i > 0) || double.IsInfinity(i)) i = 1;
                _invI = 1.0 / i; _c4 = 2.0 / 5.0 * _p.N4 * i * i; _c6 = 8.0 / 35.0 * _p.N6 * i * i * i; _e4 = _p.N4 * i * i; _e6 = _p.N6 * i * i * i;
            }
        }

        private string Op(string name) => _op ? name + Kernels.SingleSuffix : name;
        private KArg Or(double v) => KArg.Real(v, _op);

        protected override double Nonlinear(GpuBuffer state, double z, GpuBuffer rate, bool wantPeak)
        {
            double aeff = _p.AreaAt(z), inv2 = 1.0 / (2 * aeff);
            GpuBuffer T = _T, Rt = _mixed ? _Rf : rate;
            if (_mixed) S.Launch("uf_d2f", _gN, state, _Tf, _n);
            else S.Copy(state, 0, _T, 0, (long)Eb * _n);
            S.Launch(Op("uf_scale_real"), _gN, T, _Wan, _n, _n);   // the analytic spectrum (with the area weight)
            _fft.Transform(T, -1, true);                            // a(t)
            bool raman = _fftRaman != null;
            if (raman)
            {
                S.Launch(Op("uf_env_raman_in"), _gN, T, _n, 1, 1, Or(inv2), _C);
                _fftRaman.Transform(_C, +1, false);
                S.Launch(Op("uf_env_raman_mul"), _gN, _C, _K, _K, _n, 1);
                _fftRaman.Transform(_C, -1, true);
            }
            if (_fftRot != null)
            {
                S.Launch("uf_rot_in", C.Groups(_m), T, _n, 1, _n, 1, inv2, _m, _Q);
                _fftRot.Transform(_Q, -1, false);
                S.Launch("uf_rot_mul", C.Groups(_m), _Q, _Kr, _m, 1);
                _fftRot.Transform(_Q, +1, true);
            }
            if (_user != null)
            {
                bool useF = _p.Responses.UsesFluence;
                double dt = _p.Time.Length > 1 ? _p.Time[1] - _p.Time[0] : 0;   // as ResponseContext: T[1] - T[0]
                if (useF) S.Launch("uf_fluence", 1, T, _n, 1, _n, 1, 2 * aeff, dt, _Fl);
                double tArr = _p.TArrivalAtStart + _p.ElementCarrierGroupDelay * (z / _p.LengthM);
                S.Launch(_user, _gN, T, _n, aeff, _tn, tArr, z, _p.LengthM, _p.Omega0, 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / _p.Omega0,
                    _Fl, useF ? 1 : 0, _U);
            }
            double kchi = _p.Chi2Coefficient == null ? 0.0 : _p.Chi2Coefficient(z, aeff);
            double invSat = double.IsNaN(_p.KerrSaturationIntensityWPerM2) ? 0 : 1.0 / _p.KerrSaturationIntensityWPerM2;
            int po = 2 * GLen;
            S.Launch(Op("uf_fld_kerr"), _gN, T, _C, _n, _p.Kerr ? 1 : 0, raman ? 1 : 0, Or(inv2), Or(1.0 / aeff), Or(_p.N2), Or(_p.RamanFraction), Or(_p.DTime),
                Or(invSat), Or(_c4), Or(_c6), Or(_e4), Or(_e6), Or(_invI), _Q, _fftRot != null ? 1 : 0, _U, _user != null ? 1 : 0, _U, 0, Or(kchi), Rt, _PartOp, po);
            _fft.Transform(Rt, +1, false);
            S.Launch(Op("uf_scale_real"), _gN, Rt, _Fr, _n, _n);
            if (_mixed) S.Launch("uf_f2d", _gN, _Rf, rate, _n);
            if (!wantPeak) return double.NaN;
            S.ReadReal(_PartOp, PartHost, po, _gN, _op, po);
            double pk = 0;
            for (int g = 0; g < _gN; g++) pk = Math.Max(pk, PartHost[po + g]);
            return pk * _p.Omega0 / PhysicalConstants.SpeedOfLightMPerS * 0.75;   // as FieldProblem: the envelope-equivalent peak
        }

        public override void Dispose()
        {
            _fft?.Dispose(); _fftRaman?.Dispose(); _fftRot?.Dispose();
            base.Dispose();
        }
    }
}
