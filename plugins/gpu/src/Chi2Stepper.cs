// Chi2Stepper.cs -- chi(2) coupled-wave propagation (Crystals.Chi2Problem) on a device, 1-D or spatial (radial or cartesian basis, WP G7):
// SHG and three-wave mixing (SFG, DFG, OPA) with optional chi(3) SPM / XPM, self-steepening and photo-ionisation with its plasma, the same
// interaction-picture steppers as the CPU (DeviceStepper), QPM domain walls as stepper breakpoints. The coupling g0 and e^{i phi} at each z
// come from Chi2Problem.CouplingAt on the host, so they are the CPU's values bit for bit. Spatial models: each field to space with the
// transverse transform (DeviceTransverse), then the same pointwise operator on every transverse point (area 1: local intensity), and
// back. The plasma term (Crystals.Chi2PlasmaDeviceSpec): the rate of every field in closed form, the density history of each field and
// transverse point by one work-item per point, the Drude index and the loss on every field at its own carrier (kernels
// uf_chi2_plasma_*; in single precision the rates from the ln W tables and the densities in units of the largest one). Four-wave mixing between the fields (Chi2DeviceSpec.Fwm): kernel uf_chi2_fwm, eight terms per
// launch, their phase factors computed on the host at each z and passed as arguments. compute.precision mixed / single: the operator (and with single the state and the linear step) from
// the single-precision program (DevicePrecision); a 1-D crystal with a plasma runs in double.
//
// Classes: Chi2Stepper (MemoryNeeded(spec), SupportsReduced(spec), Precision)
using System;
using System.Collections.Generic;
using System.Numerics;
using UltrafastEngine.Crystals;
using UltrafastEngine.Physics;
using UltrafastEngine.Numerics;

namespace UltrafastEngine.Plugins.Gpu
{
    public sealed class Chi2Stepper : DeviceStepper
    {
        private readonly Chi2DeviceSpec _p;
        private readonly int _n, _K, _M, _block, _gN;
        private readonly GpuFft _fft, _fftOp;
        private readonly GpuBuffer _T, _Y, _xf, _xa, _St;
        private readonly DeviceTransverse _tr;      // spatial models: the transverse transforms of the K fields, else null
        private readonly double[] _ka;
        private readonly bool _op, _mixed;          // operator in single precision; with the state in double (mixed)
        private readonly GpuBuffer _Tf, _Rf, _PartOp;
        // plasma: parameters, intensity and rate per field, total intensity, density and loss sums, peak density per row, per-group peaks
        private readonly Chi2PlasmaDeviceSpec _pl;
        private readonly GpuBuffer _plPrm, _plI, _plW, _plIt, _plRho, _plLoss, _plPeak, _plPart, _plTab;
        private readonly double _plScale;
        private readonly double[] _plPartHost;
        // four-wave mixing: five integers per term and the carrier rows e^{-i offset t}
        private const int FwmPerLaunch = 8;
        private readonly GpuBuffer _fwmPrm, _fwmCar;

        /// <summary>True when the operator runs in single precision with the state in double (compute.precision mixed).</summary>
        public bool Mixed => _mixed;
        /// <summary>The arithmetic this stepper runs (Double when reduced precision was asked on a grid the built-in FFT cannot take, or with a plasma).</summary>
        public DevicePrecision Precision => Single ? DevicePrecision.Single : _mixed ? DevicePrecision.Mixed : DevicePrecision.Double;

        /// <summary>Whether <paramref name="p"/> can run in reduced (mixed or single) precision: not a 1-D crystal with a plasma (one sequential scan, kept in double),
        /// and with power-of-two sizes (the built-in FFT; also across a cartesian grid).</summary>
        public static bool SupportsReduced(Chi2DeviceSpec p) => (p.Plasma == null || p.Spatial) && GpuFft.BuiltInSupports(p.N)
            && (!p.Cartesian || (GpuFft.BuiltInSupports(p.Nx) && (p.Ny == 1 || GpuFft.BuiltInSupports(p.Ny))));

        public Chi2Stepper(GpuStream s, Chi2DeviceSpec p, bool allowVendorFft = true, bool mixed = false)
            : this(s, p, allowVendorFft, mixed ? DevicePrecision.Mixed : DevicePrecision.Double) { }

        public Chi2Stepper(GpuStream s, Chi2DeviceSpec p, bool allowVendorFft, DevicePrecision precision)
            : base(s, p.K * p.M, p.N, p.LinearRate, p.LengthM, s.Context.Groups((long)p.N * p.M) + 4, precision == DevicePrecision.Single && SupportsReduced(p))
        {
            _op = precision != DevicePrecision.Double && SupportsReduced(p);
            _mixed = _op && !Single;
            if (_op) C.EnsureSingle();
            _p = p; _n = p.N; _K = p.K; _M = p.M; _block = _M * _n;
            int ob = _op ? 8 : 16;                  // bytes of one complex operator element
            _fft = new GpuFft(s, _n, _K * _M, allowVendorFft, Single);
            _fftOp = _mixed ? new GpuFft(s, _n, _K * _M, allowVendorFft, true) : _fft;
            if (_mixed) { _Tf = Buf(8L * Len); _Rf = Buf(8L * Len); _PartOp = Buf(PartHost.Length * 8L); }
            else _PartOp = Part;
            _T = Buf(Len * (long)Math.Max(ob, Eb));
            if (p.Spatial)
            {
                _tr = new DeviceTransverse(s, Buf, _n, _M, _K, p.Cartesian, p.Nx, p.Ny, p.Matrix, p.Scale, _op);
                _Y = Buf(Len * (long)ob);
            }
            _xf = Buf(8L * _K * _K); S.WriteReal(_xf, p.XpmFactor, _op);
            _xa = Buf(8L * _K * _K); S.WriteReal(_xa, p.XpmArea, _op);
            if (p.Steepening != null)
            {
                // per field (its own carrier), the same factor on every transverse point
                var st = new double[Len];
                for (int j = 0; j < _K; j++) for (int m = 0; m < _M; m++) Array.Copy(p.Steepening, j * _n, st, ((long)j * _M + m) * _n, _n);
                _St = Buf(8L * Len); S.WriteReal(_St, Natural(st, _K * _M), Single);
            }
            _ka = new double[3];
            for (int j = 0; j < _K; j++) _ka[j] = p.Omega0[j] / PhysicalConstants.SpeedOfLightMPerS;
            _gN = C.Groups(_block);
            if (p.Plasma != null)
            {
                _pl = p.Plasma;
                var prm = _pl.Parameters;
                _plScale = 1;
                if (_op)
                {
                    // single and mixed: densities in units of the largest one (rho^2 and W rho overflow float), with the coefficients that
                    // multiply a density scaled to match; the rates from the ln tables
                    int st = Chi2PlasmaDeviceSpec.Stride;
                    double top = 0;
                    for (int j = 0; j < _K; j++) top = Math.Max(top, Math.Max(prm[j * st + Chi2PlasmaDeviceSpec.DensityM3], prm[j * st + Chi2PlasmaDeviceSpec.InitialDensityM3]));
                    if (top > 0) _plScale = top;
                    prm = (double[])prm.Clone();
                    for (int j = 0; j < _K; j++)
                    {
                        int o = j * st;
                        prm[o + Chi2PlasmaDeviceSpec.DensityM3] /= _plScale; prm[o + Chi2PlasmaDeviceSpec.InitialDensityM3] /= _plScale;
                        prm[o + Chi2PlasmaDeviceSpec.EnergyJ] *= _plScale; prm[o + Chi2PlasmaDeviceSpec.Drude] *= _plScale; prm[o + Chi2PlasmaDeviceSpec.RecombinationBeta] *= _plScale;
                        // only the closed forms (double) read these; they can lie outside the float range
                        prm[o + Chi2PlasmaDeviceSpec.SigmaK] = 0; prm[o + Chi2PlasmaDeviceSpec.NeutralM3] = 0; prm[o + Chi2PlasmaDeviceSpec.RateN0] = 0;
                    }
                    var tables = _pl.LnRateTable();
                    _plTab = Buf(8L * tables.Length); S.WriteReal(_plTab, tables, true);
                }
                _plPrm = Buf(8L * prm.Length); S.WriteReal(_plPrm, prm, _op);
                _plI = Buf(8L * Len); _plW = Buf(8L * Len);
                _plIt = Buf(8L * _block); _plRho = Buf(8L * _block); _plLoss = Buf(8L * _block);
                _plPeak = Buf(8L * _M); S.WriteReal(_plPeak, new double[_M], _op);
                _plPartHost = new double[_gN];
                _plPart = Buf(8L * _gN);
            }
            if (p.Fwm != null)
            {
                var rows = new List<Complex[]>();
                var prm = new double[5 * p.Fwm.Length];
                for (int t = 0; t < p.Fwm.Length; t++)
                {
                    var w = p.Fwm[t];
                    int row = -1;
                    if (w.Carrier != null) { row = rows.FindIndex(r => ReferenceEquals(r, w.Carrier)); if (row < 0) { row = rows.Count; rows.Add(w.Carrier); } }
                    prm[5 * t] = w.A; prm[5 * t + 1] = w.B; prm[5 * t + 2] = w.C; prm[5 * t + 3] = w.D; prm[5 * t + 4] = row;
                }
                _fwmPrm = Buf(8L * prm.Length); S.WriteReal(_fwmPrm, prm, _op);
                var car = new Complex[Math.Max(1, rows.Count) * _n];
                for (int r = 0; r < rows.Count; r++) Array.Copy(Natural(rows[r], 1), 0, car, r * _n, _n);
                _fwmCar = Buf(16L * car.Length); S.WriteComplex(_fwmCar, car, _op);
            }
        }

        /// <summary>Adds the four-wave terms at z to <paramref name="rate"/> (in time), from the fields <paramref name="T"/> (in time).</summary>
        private void FourWave(GpuBuffer T, GpuBuffer rate, double z)
        {
            for (int first = 0; first < _p.Fwm.Length; first += FwmPerLaunch)
            {
                int count = Math.Min(FwmPerLaunch, _p.Fwm.Length - first);
                var g = new double[2 * FwmPerLaunch];
                for (int k = 0; k < count; k++)
                {
                    var w = _p.Fwm[first + k];
                    var v = Complex.ImaginaryOne * w.Coefficient * Complex.FromPolarCoordinates(1, w.PhasePerM * z);
                    g[2 * k] = v.Real; g[2 * k + 1] = v.Imaginary;
                }
                KArg R(int i) => KArg.Real(g[i], _op);
                S.Launch(_op ? "uf_chi2_fwm" + Kernels.SingleSuffix : "uf_chi2_fwm", _gN, T, _fwmPrm, _fwmCar, _n, _block, first, count,
                    R(0), R(1), R(2), R(3), R(4), R(5), R(6), R(7), R(8), R(9), R(10), R(11), R(12), R(13), R(14), R(15), rate);
            }
        }

        public static long MemoryNeeded(Chi2DeviceSpec p)
        {
            long block = (long)p.N * p.M, len = block * p.K;
            return 16L * len * 16 + 8L * len
                + (p.Spatial ? 16L * len + DeviceTransverse.MemoryNeeded(p.N, p.M, p.K, p.Cartesian) : 0)
                + (p.Plasma != null ? 8L * (2L * len + 3L * block + p.Plasma.Parameters.Length + p.M + block) : 0)
                + (p.Fwm != null ? p.Fwm.Length * (40L + 16L * p.N) : 0);   // block bounds the work groups of the per-group peaks
        }

        protected override double NextBreakpoint(double z) => _p.NextBreakpoint(z);

        protected override double Nonlinear(GpuBuffer state, double z, GpuBuffer rate, bool wantPeak)
        {
            var (g0, ep) = _p.CouplingAt(z);
            double w2 = _K > 2 ? _p.Omega0[2] : 0.0;
            bool sp = _tr != null;
            if (_op)
            {
                GpuBuffer src = state, T = _T, Rt = sp ? _Y : rate;
                if (_mixed) { S.Launch("uf_d2f", GLen, state, _Tf, Len); src = _Tf; if (!sp) { T = _Tf; Rt = _Rf; } }
                if (sp) _tr.ToSpace(src, T); else if (!_mixed) S.Copy(state, 0, T, 0, 8L * Len);
                _fftOp.Transform(T, -1, true);
                S.Launch("uf_chi2" + Kernels.SingleSuffix, _gN, T, _block, _K, _p.Shg ? 1 : 0, (float)g0, (float)ep.Real, (float)ep.Imaginary, (float)_p.Omega0[0], (float)_p.Omega0[1], (float)w2,
                    (float)_p.N2, (float)_ka[0], (float)_ka[1], (float)_ka[2], _xf, _xa, Rt, _PartOp, 0);
                if (_pl != null)
                {
                    string f = Kernels.SingleSuffix;
                    S.Launch("uf_chi2_plasma_rate" + f, _gN, T, _block, _K, _plPrm, _plTab, PlasmaDeviceSpec.TableN, (float)PlasmaDeviceSpec.LnIMin,
                        (float)((PlasmaDeviceSpec.LnIMax - PlasmaDeviceSpec.LnIMin) / (PlasmaDeviceSpec.TableN - 1)), _plI, _plW, _plIt);
                    S.Launch("uf_chi2_plasma_scan" + f, C.Groups(_M), _plI, _plW, _n, _M, _K, _plPrm, (float)_pl.DtS, _plRho, _plLoss, _plPeak, _pl.Exponential ? 1 : 0);
                    S.Launch("uf_chi2_plasma_add" + f, _gN, T, _block, _K, _plPrm, _pl.Absorption ? 1 : 0, _plRho, _plLoss, _plIt, Rt, _plPart);
                }
                if (_fwmPrm != null) FourWave(T, Rt, z);
                _fftOp.Transform(Rt, +1, false);
                if (sp) _tr.ToK(Rt, _mixed ? _Rf : rate);
                if (_mixed) S.Launch("uf_f2d", GLen, _Rf, rate, Len);
            }
            else
            {
                GpuBuffer Rt = sp ? _Y : rate;
                if (sp) _tr.ToSpace(state, _T); else S.Copy(state, 0, _T, 0, 16L * Len);
                _fft.Transform(_T, -1, true);                      // A_j(t) (at every transverse point)
                S.Launch("uf_chi2", _gN, _T, _block, _K, _p.Shg ? 1 : 0, g0, ep.Real, ep.Imaginary, _p.Omega0[0], _p.Omega0[1], w2,
                    _p.N2, _ka[0], _ka[1], _ka[2], _xf, _xa, Rt, Part, 0);
                if (_pl != null)
                {
                    // the plasma term after chi(2) and chi(3), before the transform back (Chi2Problem.Nonlinear); one density history per point
                    S.Launch("uf_chi2_plasma_rate", _gN, _T, _block, _K, _plPrm, _plPrm, 0, 0.0, 1.0, _plI, _plW, _plIt);
                    S.Launch("uf_chi2_plasma_scan", C.Groups(_M), _plI, _plW, _n, _M, _K, _plPrm, _pl.DtS, _plRho, _plLoss, _plPeak, _pl.Exponential ? 1 : 0);
                    S.Launch("uf_chi2_plasma_add", _gN, _T, _block, _K, _plPrm, _pl.Absorption ? 1 : 0, _plRho, _plLoss, _plIt, Rt, _plPart);
                }
                if (_fwmPrm != null) FourWave(_T, Rt, z);
                _fft.Transform(Rt, +1, false);
                if (sp) _tr.ToK(Rt, rate);
            }
            if (_St != null) S.Launch(K("uf_scale_real_mod"), GLen, rate, _St, Len, Len);
            if (!wantPeak) return double.NaN;
            S.ReadReal(_PartOp, PartHost, 0, _gN, _op, 0);
            double pk = 0;
            for (int g = 0; g < _gN; g++) pk = Math.Max(pk, PartHost[g]);
            if (_pl != null)
            {
                S.ReadReal(_plPart, _plPartHost, 0, _gN, _op, 0);
                for (int g = 0; g < _gN; g++) pk = Math.Max(pk, _plPartHost[g]);
            }
            return Math.Max(pk, 1e-30);                         // as Chi2Problem.Nonlinear
        }

        public override void Dispose()
        {
            if (_pl != null && _plPeak != null && _pl.ReportPeakDensity != null)
            {
                try { var pk = new double[_M]; S.ReadReal(_plPeak, pk, 0, _M, _op, 0); double mx = 0; foreach (var v in pk) mx = Math.Max(mx, v); _pl.ReportPeakDensity(mx * _plScale); }
                catch (GpuException) { }   // a failed device: the CPU fall-back records the density itself
            }
            _fft?.Dispose(); if (_mixed) _fftOp?.Dispose(); _tr?.Dispose();
            base.Dispose();
        }
    }
}
