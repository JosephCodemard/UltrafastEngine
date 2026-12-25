using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;

namespace UltrafastEngine.Plugins.Gpu
{
    /// <summary>
    /// Interaction-picture Runge-Kutta integration on a device, the same schemes as the CPU
    /// (<see cref="Steppers.AdaptiveErk43Ip"/> and <see cref="Steppers.FixedRk4Ip"/>): identical stages, step control
    /// and B-integral accounting. Subclasses supply the nonlinear operator. Everything stays on the device; per step the
    /// host reads back only the error and peak partial results (a few hundred numbers), in one transfer when the subclass keeps the
    /// peaks of the stages in slots (<see cref="NonlinearToSlot"/>, <see cref="ReadStepPartials"/>): each blocking read drains the
    /// device queue, and the Simpson B-integral needs the peaks of stages 2 and 3 as well (a read per stage made the Metal run of
    /// tutorial 8 1.6 times slower). With <see cref="Single"/>
    /// (compute.precision single) the state, the linear operator and every stage are float pairs and the kernels of the
    /// single-precision program run (<see cref="Kernels.SingleSuffix"/>); step control and the B-integral stay double on the host.
    /// </summary>
    public abstract class DeviceStepper : IDisposable
    {
        protected readonly GpuStream S;
        protected readonly GpuContext C;
        protected readonly int Len, Rows, RowLen;
        protected readonly GpuBuffer L, Part;
        protected readonly double[] PartHost;
        protected readonly int GLen;
        private readonly List<GpuBuffer> _all = new List<GpuBuffer>();
        protected readonly double LengthM;
        /// <summary>True when the state and the linear step are in single precision (compute.precision single).</summary>
        protected readonly bool Single;
        /// <summary>Bytes of one complex state element (16, or 8 in single precision).</summary>
        protected readonly int Eb;

        /// <param name="rows">number of contiguous spectra of length <paramref name="rowLen"/> in the state</param>
        protected DeviceStepper(GpuStream s, int rows, int rowLen, Complex[] linearRate, double lengthM, int extraPart, bool single = false)
        {
            S = s; C = s.Context; Rows = rows; RowLen = rowLen; Len = rows * rowLen; LengthM = lengthM;
            Single = single; Eb = single ? 8 : 16;
            if (single) C.EnsureSingle();
            GLen = C.Groups(Len);
            PartHost = new double[Math.Max(2 * GLen, extraPart)];
            Part = Buf(PartHost.Length * 8L);
            L = Buf(Len * (long)Eb); S.WriteComplex(L, Natural(linearRate, rows), single);
        }

        /// <summary>The kernel <paramref name="name"/> of the state's program (the single-precision one when <see cref="Single"/>).</summary>
        protected string K(string name) => Single ? name + Kernels.SingleSuffix : name;
        /// <summary>A <c>real</c> scalar argument in the state's precision.</summary>
        protected KArg R(double v) => KArg.Real(v, Single);

        protected GpuBuffer Buf(long bytes) { var b = C.Alloc(bytes); _all.Add(b); return b; }

        /// <summary>Centred engine order -> natural FFT order, per row of the given count (swap of halves).</summary>
        internal static Complex[] Natural(Complex[] centred, int rows)
        {
            int n = centred.Length / rows, h = n / 2;
            var r = new Complex[centred.Length];
            for (int c = 0; c < rows; c++)
                for (int j = 0; j < n; j++) r[c * n + j] = centred[c * n + (j + h) % n];
            return r;
        }

        internal static double[] Natural(double[] centred, int rows = 1)
        {
            int n = centred.Length / rows, h = n / 2;
            var r = new double[centred.Length];
            for (int c = 0; c < rows; c++)
                for (int j = 0; j < n; j++) r[c * n + j] = centred[c * n + (j + h) % n];
            return r;
        }

        /// <summary>rate = N(state) at z; k0 x peak index change when <paramref name="wantPeak"/> (else NaN).</summary>
        protected abstract double Nonlinear(GpuBuffer state, double z, GpuBuffer rate, bool wantPeak);
        /// <summary>Power-weighted mean over peak of the index change at the last <see cref="Nonlinear"/> call with wantPeak
        /// (as <see cref="IMeanIndexChange.LastMeanToPeak"/>); NaN when the subclass does not compute it.</summary>
        protected double LastMeanToPeak = double.NaN;
        /// <summary>True when <see cref="LastMeanToPeak"/> is set: the stepper then accumulates the pulse-averaged B-integral as the CPU
        /// steppers do; otherwise StepStatistics.BIntegralPulseAveragedRad stays NaN and the executor estimates it.</summary>
        protected virtual bool ReportsMean => false;
        protected virtual double AreaAt(double z) => 1.0;

        /// <summary>Peak slots of one step (1..3): stages 2, 3 and the end stage (adaptive), or stages 1, 2 and 3 (fixed).</summary>
        protected const int PeakSlots = 3;
        /// <summary>k0 x the peak index change and the mean-to-peak ratio of each slot, set by <see cref="ReadStepPartials"/>.</summary>
        protected readonly double[] SlotPeak = new double[PeakSlots + 1], SlotMeanToPeak = new double[PeakSlots + 1];
        /// <summary>rate = N(state) at z, with the peak partials left on the device in slot <paramref name="slot"/> (1..<see cref="PeakSlots"/>)
        /// for <see cref="ReadStepPartials"/>. The default evaluates with wantPeak and reads at once (one transfer per call).</summary>
        protected virtual void NonlinearToSlot(GpuBuffer state, double z, GpuBuffer rate, int slot)
        {
            SlotPeak[slot] = Nonlinear(state, z, rate, true); SlotMeanToPeak[slot] = LastMeanToPeak;
        }
        /// <summary>Reads the error partials (Part[0, 2 GLen), when <paramref name="withError"/>) and slots 1..<paramref name="slots"/> into
        /// <see cref="PartHost"/>, <see cref="SlotPeak"/> and <see cref="SlotMeanToPeak"/>; a subclass with slots does it in one transfer.</summary>
        protected virtual void ReadStepPartials(bool withError, int slots)
        {
            if (withError) S.ReadReal(Part, PartHost, 0, 2 * GLen, Single, 0);
        }
        /// <summary>Called once with the initial state (centred spectra) before the first operator evaluation.</summary>
        protected virtual void Prepare(Complex[] a0) { }
        /// <summary>The first breakpoint strictly after z (QPM domain walls; <see cref="IBreakpoints"/>), or +infinity.</summary>
        protected virtual double NextBreakpoint(double z) => double.PositiveInfinity;

        // The state updates. In single precision the state is a compensated pair (hi, lo) of float buffers (Kernels.cs, uf_lin_c);
        // in double the lo buffers are null and the plain kernels run.
        private GpuBuffer Lo(long bytes) => Single ? Buf(bytes) : null;
        private void StateMul(GpuBuffer half, GpuBuffer a, GpuBuffer aLo, GpuBuffer dst, GpuBuffer dstLo)
        {
            if (Single) S.Launch("uf_lin_c" + Kernels.SingleSuffix, GLen, half, a, aLo, dst, dstLo, Len);
            else Mul(half, a, dst);
        }
        private void Beta(GpuBuffer half, GpuBuffer aI, GpuBuffer aILo, GpuBuffer k1, GpuBuffer k2, GpuBuffer k3, double h, GpuBuffer beta, GpuBuffer betaLo)
        {
            if (Single) S.Launch("uf_rk_beta_c" + Kernels.SingleSuffix, GLen, half, aI, aILo, k1, k2, k3, (float)h, beta, betaLo, Len);
            else S.Launch("uf_rk_beta", GLen, half, aI, k1, k2, k3, h, beta, Len);
        }
        private void Final(GpuBuffer beta, GpuBuffer betaLo, GpuBuffer k4, double h, GpuBuffer a, GpuBuffer aLo)
        {
            if (Single) S.Launch("uf_rk_final_c" + Kernels.SingleSuffix, GLen, beta, betaLo, k4, (float)h, a, aLo, Len);
            else S.Launch("uf_rk_final", GLen, beta, k4, h, a, Len);
        }
        private unsafe void UploadState(GpuBuffer a, GpuBuffer aLo, Complex[] v)
        {
            if (!Single) { S.Write(a, v); return; }
            var hi = new float[2 * v.Length]; var lo = new float[2 * v.Length];
            for (int i = 0; i < v.Length; i++)
            {
                float x = (float)v[i].Real, y = (float)v[i].Imaginary;
                hi[2 * i] = x; hi[2 * i + 1] = y; lo[2 * i] = (float)(v[i].Real - x); lo[2 * i + 1] = (float)(v[i].Imaginary - y);
            }
            fixed (float* q = hi) S.Write(a, 0, q, 4L * hi.Length);
            fixed (float* q = lo) S.Write(aLo, 0, q, 4L * lo.Length);
        }
        private Complex[] ReadState(GpuBuffer a, GpuBuffer aLo)
        {
            var res = new Complex[Len];
            S.ReadComplex(a, res, Single);
            if (Single) { var lo = new Complex[Len]; S.ReadComplex(aLo, lo, true); for (int i = 0; i < Len; i++) res[i] += lo[i]; }
            return res;
        }

        /// <summary>A rate buffer (one precision, no compensated pair) read back to the host, natural order.</summary>
        private Complex[] ReadRate(GpuBuffer k) { var res = new Complex[Len]; S.ReadComplex(k, res, Single); return res; }

        private void Exp(double h, GpuBuffer dst) => S.Launch(K("uf_exp"), GLen, L, R(h), dst, Len);
        private void Mul(GpuBuffer a, GpuBuffer b, GpuBuffer dst) => S.Launch(K("uf_mul"), GLen, a, b, dst, Len);
        private void Axpy(GpuBuffer y, double s, GpuBuffer x, GpuBuffer dst) => S.Launch(K("uf_axpy"), GLen, y, R(s), x, dst, Len);

        private double AreaLimitedStep(double z, double h, double limit)
        {
            for (int it = 0; it < 40; it++)
            {
                double a0 = AreaAt(z), a1 = AreaAt(z + h), am = AreaAt(z + 0.5 * h);
                if (a0 <= 0 || a1 <= 0) return h;
                double v = Math.Abs(Math.Log(am / a0)) + Math.Abs(Math.Log(a1 / am));
                if (v <= limit) return h;
                h *= 0.5;
            }
            return h;
        }

        public Complex[] Propagate(Complex[] a0, StepperSettings st, StepStatistics stats, Action<double> progress)
        {
            Prepare(a0);
            Complex[] r;
            if (string.Equals(st.Method, "rk4ip", StringComparison.OrdinalIgnoreCase) || string.Equals(st.Method, "fixed", StringComparison.OrdinalIgnoreCase))
                r = Fixed(a0, st, stats, progress);
            else r = Adaptive(a0, st, stats, progress);
            return Natural(r, Rows);   // the swap is its own inverse (even lengths)
        }

        private Complex[] Adaptive(Complex[] a0In, StepperSettings st, StepStatistics stats, Action<double> progress)
        {
            double Lm = LengthM;
            long bytes = Len * (long)Eb;   // half: in single precision followed by the propagator's norm correction (uf_exp)
            GpuBuffer a = Buf(bytes), kN = Buf(bytes), half = Buf(Single ? 2 * bytes : bytes), aI = Buf(bytes), k1 = Buf(bytes), k2 = Buf(bytes), k3 = Buf(bytes),
                      k4 = Buf(bytes), k5 = Buf(bytes), tmp = Buf(bytes), beta = Buf(bytes), a4 = Buf(bytes);
            GpuBuffer aLo = Lo(bytes), aILo = Lo(bytes), betaLo = Lo(bytes), a4Lo = Lo(bytes);
            UploadState(a, aLo, Natural(a0In, Rows));
            double pk = Nonlinear(a, 0, kN, true), rk = LastMeanToPeak;
            if (ReportsMean) stats.BIntegralPulseAveragedRad = 0;   // accumulated as in Steppers.AdaptiveErk43Ip
            double h = pk > 0 ? Math.Min(Lm, st.MaxNonlinearPhasePerStepRad / pk) : Lm;
            h = Math.Min(h, st.MaxStepM);
            double z = 0, lastReport = 0;
            int guard = 0;
            stats.Method = "erk4(3)-ip (adaptive, tol " + st.Tolerance.ToString("G2", CultureInfo.InvariantCulture) + ")";
            // as Steppers.AdaptiveErk43Ip: the state-dependent cap (StepperSettings.StateStepCap) at z = 0, and on the end state of every
            // StateStepCapEvery-th step; the state and its rate N(a) (the FSAL k5) are read back to the host for it (centred order)
            double stateCap = st.StateStepCap != null ? st.StateStepCap(a0In, Natural(ReadRate(kN), Rows), 0, Steppers.StepSafety) : double.PositiveInfinity; int sinceCap = 0;
            h = Math.Min(h, stateCap);
            while (z < Lm * (1 - 1e-12))
            {
                if (++guard > st.MaxSteps) stats.Notes.Add("maximum step count reached at z = " + z.ToString("G4", CultureInfo.InvariantCulture) + " m; finished with the last step size");
                h = Math.Min(h, Lm - z);
                h = Math.Min(h, st.MaxStepM);
                h = Math.Min(h, stateCap);
                h = AreaLimitedStep(z, h, st.MaxAreaChangePerStep);
                h = Math.Max(h, Math.Min(st.MinStepM, Lm - z));
                bool onWall = false;
                {   // as Steppers.AdaptiveErk43Ip: land on every breakpoint
                    double zb = NextBreakpoint(z + 1e-12 * Lm);
                    if (zb < z + h * (1 + Steppers.WallSnapFraction)) { h = zb - z; onWall = true; }
                }
                double zEnd = onWall ? z + h * (1 - 1e-9) : z + h;   // end-of-step stages on this side of a wall
                Exp(0.5 * h, half);
                StateMul(half, a, aLo, aI, aILo);
                Mul(half, kN, k1);
                Axpy(aI, 0.5 * h, k1, tmp); NonlinearToSlot(tmp, z + 0.5 * h, k2, 1);   // mid-step peaks for the Simpson B-integral
                Axpy(aI, 0.5 * h, k2, tmp); NonlinearToSlot(tmp, z + 0.5 * h, k3, 2);
                S.Launch(K("uf_axpy_mul"), GLen, half, aI, R(h), k3, tmp, Len);
                Nonlinear(tmp, zEnd, k4, false);
                Beta(half, aI, aILo, k1, k2, k3, h, beta, betaLo);
                Final(beta, betaLo, k4, h, a4, a4Lo);
                NonlinearToSlot(a4, zEnd, k5, 3);
                S.Launch(K("uf_rk_err"), GLen, beta, a4, k4, k5, R(h), Len, Part, 0);
                ReadStepPartials(true, 3);   // the error and the three peaks: one device-host transfer per step
                double pk2 = SlotPeak[1], rk2 = SlotMeanToPeak[1], pk3 = SlotPeak[2], rk3 = SlotMeanToPeak[2], pk5 = SlotPeak[3], rk5 = SlotMeanToPeak[3];
                double num = 0, den = 0;
                for (int g = 0; g < GLen; g++) { num += PartHost[g]; den += PartHost[GLen + g]; }
                double err = den > 0 ? Math.Sqrt(num) / Math.Sqrt(den) : 0.0;
                bool forced = h <= st.MinStepM * 1.0000001 || guard > st.MaxSteps;
                bool capCheck = st.StateStepCap != null && sinceCap + 1 >= st.StateStepCapEvery;
                Complex[] endState = null, endRate = null;
                if (capCheck) { endState = Natural(ReadState(a4, a4Lo), Rows); endRate = Natural(ReadRate(k5), Rows); }
                bool capOk = !capCheck || forced || h <= st.StateStepCap(endState, endRate, zEnd, 1.0);   // the cap holds over the step (as the CPU)
                if ((err <= st.Tolerance || forced) && capOk)
                {
                    stats.Accepted++;
                    stats.BIntegralRad += Steppers.BIntegralStep(pk, 0.5 * (pk2 + pk3), pk5, h);   // Simpson, as Steppers.AdaptiveErk43Ip
                    if (ReportsMean) stats.BIntegralPulseAveragedRad += Steppers.BIntegralStep(pk * rk, 0.5 * (pk2 * rk2 + pk3 * rk3), pk5 * rk5, h);
                    stats.MinStepM = Math.Min(stats.MinStepM, h); stats.MaxStepM = Math.Max(stats.MaxStepM, h);
                    z += h; pk = pk5; rk = rk5;
                    stats.AcceptedZ?.Add(z);   // the depths a persisting plasma is frozen at (as Steppers.AdaptiveErk43Ip)
                    { var t = a; a = a4; a4 = t; t = kN; kN = k5; k5 = t; t = aLo; aLo = a4Lo; a4Lo = t; }
                    if (onWall && z < Lm * (1 - 1e-12)) { pk = Nonlinear(a, z + 1e-9 * h, kN, true); rk = LastMeanToPeak; }   // the other side of the wall
                    if (capCheck)
                    {
                        if (onWall && z < Lm * (1 - 1e-12)) endRate = Natural(ReadRate(kN), Rows);   // the rate on the other side of the wall
                        stateCap = Math.Min(stateCap, st.StateStepCap(endState, endRate, z, Steppers.StepSafety)); sinceCap = 0;
                    }
                    else if (st.StateStepCap != null) sinceCap++;
                    if (forced && err > st.Tolerance && !stats.Notes.Contains("tolerance not met at minimum step")) stats.Notes.Add("tolerance not met at minimum step");
                    if (progress != null && (z / Lm - lastReport >= 0.005 || z >= Lm * (1 - 1e-12))) { lastReport = z / Lm; progress(Math.Min(1.0, z / Lm)); }
                }
                else stats.Rejected++;
                double factor = err > 0 ? Steppers.StepSafety * Math.Pow(st.Tolerance / err, 0.25) : 2.0;
                h *= Math.Min(2.0, Math.Max(0.5, factor));
                if (!capOk) h = Math.Min(h, st.StateStepCap(endState, endRate, zEnd, Steppers.StepSafety));   // the retry, as Steppers.AdaptiveErk43Ip
                if (guard > st.MaxSteps + 10) break;
            }
            return ReadState(a, aLo);
        }

        private Complex[] Fixed(Complex[] a0In, StepperSettings st, StepStatistics stats, Action<double> progress)
        {
            long bytes = Len * (long)Eb;
            GpuBuffer a = Buf(bytes), k = Buf(bytes), half = Buf(Single ? 2 * bytes : bytes), aI = Buf(bytes), k1 = Buf(bytes), k2 = Buf(bytes), k3 = Buf(bytes),
                      tmp = Buf(bytes), beta = Buf(bytes);
            GpuBuffer aLo = Lo(bytes), aILo = Lo(bytes), betaLo = Lo(bytes);
            UploadState(a, aLo, Natural(a0In, Rows));
            double peakRate = Nonlinear(a, 0, k, true);
            int steps = st.FixedSteps;
            if (steps <= 0)
            {
                double b = 2.0 * peakRate * LengthM;
                long fromB = (long)Math.Ceiling(b / Math.Max(1e-9, st.MaxNonlinearPhasePerStepRad));
                double logVar = 0; int samples = 1001; double prev = AreaAt(0);
                for (int i = 1; i < samples; i++) { double ar = AreaAt(LengthM * i / (samples - 1)); if (ar > 0 && prev > 0) logVar += Math.Abs(Math.Log(ar / prev)); prev = ar; }
                long fromA = (long)Math.Ceiling(logVar / Math.Max(1e-6, st.MaxAreaChangePerStep));
                long fromMax = double.IsInfinity(st.MaxStepM) ? 1 : (long)Math.Ceiling(LengthM / st.MaxStepM);
                steps = (int)Math.Min(st.MaxSteps, Math.Max(1, Math.Max(fromB, Math.Max(fromA, fromMax))));
            }
            double h = LengthM / steps;
            Exp(0.5 * h, half);
            int every = Math.Max(1, steps / 200);
            stats.Method = "rk4ip (fixed)";
            if (ReportsMean) stats.BIntegralPulseAveragedRad = 0;   // accumulated as in Steppers.FixedRk4Ip
            if (NextBreakpoint(0) < LengthM) stats.Notes.Add(Steppers.FixedStepsIgnoreBreakpoints);
            // B-integral by Simpson's rule per step, as Steppers.FixedRk4Ip: the end rate is the next step's first stage
            double open0 = 0, open0R = 0, openM = 0, openMR = 0;
            void CloseStep(double pkEnd, double rkEnd)
            {
                stats.BIntegralRad += Steppers.BIntegralStep(open0, openM, pkEnd, h);
                if (ReportsMean) stats.BIntegralPulseAveragedRad += Steppers.BIntegralStep(open0R, openMR, pkEnd * rkEnd, h);
            }
            for (int s = 0; s < steps; s++)
            {
                double z = s * h;
                StateMul(half, a, aLo, aI, aILo);
                NonlinearToSlot(a, z, k, 1);
                Mul(half, k, k1);
                Axpy(aI, 0.5 * h, k1, tmp); NonlinearToSlot(tmp, z + 0.5 * h, k2, 2);
                Axpy(aI, 0.5 * h, k2, tmp); NonlinearToSlot(tmp, z + 0.5 * h, k3, 3);
                S.Launch(K("uf_axpy_mul"), GLen, half, aI, R(h), k3, tmp, Len);
                Nonlinear(tmp, z + h, k, false);
                Beta(half, aI, aILo, k1, k2, k3, h, beta, betaLo);
                Final(beta, betaLo, k, h, a, aLo);
                ReadStepPartials(false, 3);   // the three peaks of the step in one transfer
                double pk = SlotPeak[1], rk = SlotMeanToPeak[1], pk2 = SlotPeak[2], rk2 = SlotMeanToPeak[2], pk3 = SlotPeak[3], rk3 = SlotMeanToPeak[3];
                if (s > 0) CloseStep(pk, rk);   // the start of this step is the end of the previous one
                stats.AcceptedZ?.Add((s + 1) * h);
                stats.Accepted++; open0 = pk; open0R = pk * rk; openM = 0.5 * (pk2 + pk3); openMR = 0.5 * (pk2 * rk2 + pk3 * rk3);
                stats.MinStepM = Math.Min(stats.MinStepM, h); stats.MaxStepM = Math.Max(stats.MaxStepM, h);
                if (progress != null && ((s + 1) % every == 0 || s == steps - 1)) progress((s + 1.0) / steps);
            }
            { double pkEnd = Nonlinear(a, LengthM, k, true); CloseStep(pkEnd, LastMeanToPeak); }
            return ReadState(a, aLo);
        }

        public virtual void Dispose()
        {
            foreach (var b in _all) b.Dispose();
            _all.Clear();
        }
    }

    /// <summary>Arithmetic of a device stepper: <c>Double</c> (everything in double), <c>Mixed</c> (state and linear step in double,
    /// the nonlinear operator and its FFTs in single precision) or <c>Single</c> (the state, the linear step and the operator in
    /// single precision; runs on FP32-only devices). compute.precision, docs/reference/speed.md.</summary>
    public enum DevicePrecision { Double, Mixed, Single }

    /// <summary>
    /// The 1-D envelope problem (<see cref="EnvelopeProblem"/>: scalar or vector Kerr, scalar or vector Raman,
    /// gas rotational (orientational) Raman, extra time-domain responses compiled to a kernel, self-steepening) on a device; the nonlinear operator mirrors EnvelopeProblem.NonlinearFast.
    /// </summary>
    public sealed class EnvelopeStepper : DeviceStepper
    {
        private readonly EnvelopeDeviceSpec _p;
        private readonly int _n, _comp, _nsig, _raman, _gN;
        private readonly GpuFft _fftState, _fftRaman, _fftRot;
        private readonly GpuBuffer _T, _C, _K, _Kb, _F, _P, _D, _Q, _Kr;
        /// <summary>WP K8a: the Kerr spectral weight g (natural order) and the work buffers of the Hermitian weighted term, or null.</summary>
        private readonly GpuBuffer _G, _T2, _R2;
        private readonly int _rot, _m, _nrot;
        private readonly string _user;              // kernel of the extra time-domain responses, or null
        private readonly bool _op;                  // nonlinear operator in single precision (compute.precision mixed or single)
        private readonly bool _mixed;               // ... with the state in double (mixed): converted on the way in and out
        private readonly GpuFft _fftOp;             // the operator's state transform (= _fftState unless mixed)
        private readonly GpuBuffer _Tf, _Rf, _PartOp;
        private readonly GpuBuffer _U, _tn, _Fl;
        // plasma (PlasmaDeviceSpec): intensity, rates per channel, table, channel data, Drude term, product for the spectral Drude term,
        // spectral factor, work space and the peak density
        private readonly GpuBuffer _plI, _plW, _plTab, _plPrm, _plDens, _plU, _plD, _plP, _plS, _plIon, _plPeak, _plEnergy, _plLnF, _plDef;
        private readonly PlasmaDeviceSpec _pl;
        private readonly double _dtResp, _lambda0;
        private readonly double _cc0;
        private readonly GpuBuffer _Cu;             // the cubic axes (6 doubles) when the element has a cubic Kerr anisotropy (WP X3)
        private readonly GpuBuffer _Wi, _Wo;        // AreaWeight in the operator's precision (input) and in the state's (rate), or null
        private readonly double _invSat;            // 1 / I_sat (0: no saturation)
        private double _invI = 1, _h4, _h6;         // the scaled higher-order coefficients (Prepare)

        /// <summary>Whether <paramref name="p"/> can run in reduced (mixed or single) precision: not with a plasma (a 1-D density history is one
        /// sequential scan, which stays on the CPU on a single-precision device) or a Kerr spectral weight, and on a power-of-two grid (also the
        /// padded orientational convolution).</summary>
        public static bool SupportsReduced(EnvelopeDeviceSpec p) => p.KerrWeight == null && p.Plasma == null && GpuFft.BuiltInSupports(p.N)
            && (p.RotationalKernelFreq == null || GpuFft.BuiltInSupports(p.RotationalKernelFreq.Length));

        public EnvelopeStepper(GpuStream s, EnvelopeDeviceSpec p, bool allowVendorFft = true, bool mixed = false)
            : this(s, p, allowVendorFft, mixed ? DevicePrecision.Mixed : DevicePrecision.Double) { }

        /// <param name="precision">the arithmetic asked for; a problem that <see cref="SupportsReduced"/> rejects runs in double
        /// (see <see cref="Precision"/>)</param>
        public EnvelopeStepper(GpuStream s, EnvelopeDeviceSpec p, bool allowVendorFft, DevicePrecision precision)
            : base(s, p.Scalar ? 1 : 2, p.N, p.LinearRate, p.LengthM, 2 * s.Context.Groups(p.N * (p.Scalar ? 1 : 2)) + 4 * (PeakSlots + 1) * s.Context.Groups(p.N) + 4,   // error, then 4 peak slots
                   precision == DevicePrecision.Single && SupportsReduced(p))
        {
            _p = p;
            _n = p.N; _comp = Rows;
            _op = precision != DevicePrecision.Double && SupportsReduced(p);
            _mixed = _op && !Single;
            if (_op) C.EnsureSingle();
            int ob = _op ? 8 : 16;   // bytes of one complex operator element
            bool ramanOn = p.RamanKernelFreq != null && p.RamanFraction > 0 && p.N2 != 0;
            _raman = !ramanOn ? 0 : (p.Scalar || p.RamanAnisoFreq == null ? 1 : 2);
            _nsig = _raman == 2 ? 5 : 1;
            _fftState = new GpuFft(s, _n, _comp, allowVendorFft, Single);
            _fftOp = _mixed ? new GpuFft(s, _n, _comp, allowVendorFft, true) : _fftState;
            if (_raman > 0) _fftRaman = new GpuFft(s, _n, _nsig, allowVendorFft, _op);
            _T = Buf(Len * (long)Eb);
            _C = Buf(_nsig * _n * (long)ob);
            if (_raman > 0)
            {
                _K = Buf(_n * (long)ob); S.WriteComplex(_K, Natural(p.RamanKernelFreq, 1), _op);
                _Kb = Buf(_n * (long)ob); S.WriteComplex(_Kb, Natural(_raman == 2 ? p.RamanAnisoFreq : p.RamanKernelFreq, 1), _op);
            }
            else { _K = _C; _Kb = _C; }
            if (p.SelfSteepening || p.PositiveMask != null)   // WP P11: no drive at omega <= 0 (PositiveMask, centred order)
            {
                var f = new double[_n];
                var om = Natural(p.OmegaOffset);
                var pm = p.PositiveMask == null ? null : Natural(p.PositiveMask);
                for (int i = 0; i < _n; i++) f[i] = (p.SelfSteepening ? 1.0 + om[i] / p.OmegaCenter : 1.0) * (pm == null ? 1.0 : pm[i]);
                _F = Buf(_n * 8L); S.WriteReal(_F, f, Single);   // applied to the rate, in the state's precision
            }
            if (p.KerrWeight != null)
            {
                if (!p.Scalar || p.RamanFraction != 0 || p.CubicAnisotropy != 0 || p.Responses != null || p.Plasma != null || p.RotationalKernelFreq != null)
                    throw new InvalidOperationException("a Kerr spectral weight runs on the device with one polarisation and the Kerr term alone");
                _G = Buf(_n * 8L); S.WriteReal(_G, Natural(p.KerrWeight), false);
                _T2 = Buf(Len * 16L); _R2 = Buf(Len * 16L);
            }
            if (p.RotationalKernelFreq != null)
            {
                _rot = p.Scalar ? 1 : 2; _nrot = p.Scalar ? 1 : 3; _m = p.RotationalKernelFreq.Length;
                _fftRot = new GpuFft(s, _m, _nrot, allowVendorFft, _op);
                _Q = Buf((long)_nrot * _m * ob);
                _Kr = Buf(_m * (long)ob); S.WriteComplex(_Kr, p.RotationalKernelFreq, _op);   // already in the transform's own (natural) order
            }
            else { _Q = _C; _m = 1; }
            _P = Buf(_n * 8L); _D = Buf(_n * 8L);
            if (p.Responses != null)
            {
                _user = UserResponseKernel.Prepare(s, p.Responses, _op);
                _U = Buf(_n * 16L);
                _tn = Buf(_n * 8L); S.WriteReal(_tn, Natural(p.Time), _op);
                _Fl = p.Responses.UsesFluence ? Buf(_n * 8L) : _P;
                _dtResp = p.Time.Length > 1 ? p.Time[1] - p.Time[0] : 0;   // as ResponseContext: T[1] - T[0]
                _lambda0 = 2 * Math.PI * UltrafastEngine.Numerics.PhysicalConstants.SpeedOfLightMPerS / p.ResponseOmega0;
            }
            else _U = _C;
            if (p.Plasma != null)
            {
                _pl = p.Plasma;
                if (p.Responses == null)
                {
                    _U = Buf(_n * 16L);
                    _dtResp = p.Time.Length > 1 ? p.Time[1] - p.Time[0] : 0;
                }
                int K = Math.Max(1, _pl.Channels);
                _plI = Buf(_n * 8L); _plW = Buf((long)K * _n * 8L);
                _plTab = Buf(Math.Max(1, _pl.LnRate.Length) * 8L); if (_pl.LnRate.Length > 0) S.Write(_plTab, _pl.LnRate);
                _plPrm = Buf(Math.Max(1, _pl.RateParameters.Length) * 8L); if (_pl.RateParameters.Length > 0) S.Write(_plPrm, _pl.RateParameters);
                var dens = new double[K]; var en = new double[K];
                for (int k = 0; k < _pl.Channels; k++) { dens[k] = _pl.DensityM3[k]; en[k] = _pl.EnergyJ[k]; }
                _plDens = Buf(K * 8L); S.Write(_plDens, dens);
                _plEnergy = Buf(K * 8L); S.Write(_plEnergy, en);
                _plU = Buf(K * 8L);   // the scan's per-channel ionised density
                _plIon = _plU;
                _plPeak = Buf(8L); S.Write(_plPeak, new double[] { 0.0 });
                if (_pl.DriftLnF != null) { _plLnF = Buf(_pl.DriftLnF.Length * 8L); S.Write(_plLnF, _pl.DriftLnF); _plDef = Buf((long)K * _n * 8L); }   // birth phase: ln f table, 1 - f per sample
                if (_pl.FrequencyResolved)
                {
                    _plD = Buf(_n * 16L); _plP = Buf(Len * 16L);
                    _plS = Buf(_n * 16L); S.Write(_plS, Natural(_pl.SpectralRate, 1));
                }
            }
            _gN = C.Groups(_n);
            _invSat = double.IsNaN(p.KerrSaturationIntensityWPerM2) ? 0 : 1.0 / p.KerrSaturationIntensityWPerM2;
            _h4 = p.N4; _h6 = p.N6;
            if (p.AreaWeight != null)
            {
                var w = Natural(p.AreaWeight);
                _Wo = Buf(_n * 8L); S.WriteReal(_Wo, w, Single);
                if (_op == Single) _Wi = _Wo; else { _Wi = Buf(_n * 8L); S.WriteReal(_Wi, w, _op); }
            }
            if (_mixed) { _Tf = Buf(Len * 8L); _Rf = Buf(Len * 8L); _PartOp = Buf(PartHost.Length * 8L); }   // float partials apart from the double ones
            else _PartOp = Part;
            _cc0 = p.N2 * (1 - p.RamanFraction) * (1 - p.CubicAnisotropy) / 3.0;
            if (p.CubicAnisotropy != 0 && !p.Scalar) { _Cu = Buf(6 * 8L); S.WriteReal(_Cu, p.CubicAxes, _op); } else _Cu = _C;
        }

        /// <summary>Device memory this stepper needs for a problem (bytes), to check against the device size.</summary>
        public static long MemoryNeeded(EnvelopeDeviceSpec p)
        {
            long len = (long)p.N * (p.Scalar ? 1 : 2);
            long nsig = p.RamanAnisoFreq != null && !p.Scalar ? 5 : 1;
            long rot = p.RotationalKernelFreq == null ? 0 : (long)p.RotationalKernelFreq.Length * ((p.Scalar ? 1 : 3) + 1);
            long user = p.Responses == null ? 0 : 2L * p.N;
            long plasma = 0;
            if (p.Plasma != null)
            {
                int K = Math.Max(1, p.Plasma.Channels);
                plasma = 8L * (p.N + (long)K * p.N + p.Plasma.LnRate.Length + p.Plasma.RateParameters.Length + 3L * K + 1) + (p.Responses == null ? 16L * p.N : 0)
                       + (p.Plasma.DriftLnF != null ? 8L * (p.Plasma.DriftLnF.Length + (long)K * p.N) : 0)
                       + (p.Plasma.FrequencyResolved ? 16L * (2L * p.N + len) : 0);
            }
            long weight = (p.KerrWeight != null ? 8L * p.N + 32L * len : 0) + (p.AreaWeight != null ? 16L * p.N : 0);
            return 16L * (len * 15 + nsig * p.N * 2 + 2 * p.N + rot) + 8L * 3 * p.N + 8L * user + (user > 0 ? 16L * p.N : 0) + plasma + weight;
        }

        protected override double AreaAt(double z) => _p.AreaAt(z);

        protected override void Prepare(Complex[] a0)
        {
            _p.CheckInitialState?.Invoke(a0);
            // single-precision operator: the powers of I are taken of I / Iref, Iref the entry peak (float overflows at I^3 above 7e12 W/m^2)
            if (_op && (_p.N4 != 0 || _p.N6 != 0))
            {
                double i = _p.EntryPeakIntensityWPerM2(a0);
                if (!(i > 0) || double.IsInfinity(i)) i = 1;
                _invI = 1.0 / i; _h4 = _p.N4 * i * i; _h6 = _p.N6 * i * i * i;
            }
        }

        /// <summary>True when this stepper evaluates the nonlinear operator in single precision with the state in double (mixed).</summary>
        public bool Mixed => _mixed;
        /// <summary>The arithmetic this stepper runs (Double when reduced precision was asked but the problem does not support it).</summary>
        public DevicePrecision Precision => Single ? DevicePrecision.Single : _mixed ? DevicePrecision.Mixed : DevicePrecision.Double;

        /// <summary>The operator in single precision (mixed and single): the same kernels as double, from the single-precision program.</summary>
        private double NonlinearReduced(GpuBuffer state, double z, GpuBuffer rate, bool wantPeak, int po, bool read)
        {
            const string f = Kernels.SingleSuffix;
            double aeff = _p.AreaAt(z), invA = 1.0 / aeff;
            GpuBuffer T, Rt;
            if (_mixed) { S.Launch("uf_d2f", GLen, state, _Tf, Len); T = _Tf; Rt = _Rf; }
            else { S.Copy(state, 0, _T, 0, 8L * Len); T = _T; Rt = rate; }
            if (_Wi != null) S.Launch("uf_scale_real" + f, GLen, T, _Wi, _n, Len);   // the pseudo-field C (Laegsgaard)
            _fftOp.Transform(T, -1, true);                         // A(t)
            if (_raman > 0)
            {
                S.Launch("uf_env_raman_in" + f, _gN, T, _n, _p.Scalar ? 1 : 0, _nsig, (float)invA, _C);
                _fftRaman.Transform(_C, +1, false);
                S.Launch("uf_env_raman_mul" + f, C.Groups((long)_n * _nsig), _C, _K, _Kb, _n, _nsig);
                _fftRaman.Transform(_C, -1, true);
            }
            if (_rot > 0)
            {
                S.Launch("uf_rot_in" + f, C.Groups(_m), T, _n, 1, _n, _p.Scalar ? 1 : 0, (float)invA, _m, _Q);
                _fftRot.Transform(_Q, -1, false);
                S.Launch("uf_rot_mul" + f, C.Groups((long)_m * _nrot), _Q, _Kr, _m, _nrot);
                _fftRot.Transform(_Q, +1, true);
            }
            if (_user != null)
            {
                int sc = _p.Scalar ? 1 : 0;
                bool useF = _p.Responses.UsesFluence;
                if (useF) S.Launch("uf_fluence" + f, 1, T, _n, 1, _n, sc, (float)aeff, (float)_dtResp, _Fl);
                double tArr = _p.TArrivalAtStart + _p.ElementCarrierGroupDelay * (z / _p.LengthM);
                S.Launch(_user, _gN, T, _n, 1, _n, sc, (float)aeff, _tn, (float)tArr, (float)z, (float)_p.LengthM, (float)_p.ResponseOmega0, (float)_lambda0, (float)aeff,
                    _P, _P, _P, 0, 0f, _Fl, useF ? 1 : 0, _U);
            }
            bool cubic = _p.CubicAnisotropy != 0 && !_p.Scalar;
            S.Launch("uf_env_kerr" + f, _gN, T, _C, _n, _p.Scalar ? 1 : 0, _raman, (float)invA, (float)_p.K0, (float)_p.N2, (float)_p.RamanFraction, (float)_p.DTime,
                (float)(_cc0 / aeff), Rt, _P, _D, _PartOp, po, _rot > 0 ? _Q : _C, _rot, _m, _user != null ? _U : _C, _user != null ? 1 : 0, _C, 0,
                (float)_p.CubicAnisotropy, cubic ? (float)(_p.K0 * _p.N2 * (1 - _p.RamanFraction) * _p.CubicAnisotropy / aeff) : 0f, _Cu,
                (float)_invSat, (float)_h4, (float)_h6, (float)_invI);
            if (wantPeak) S.Launch("uf_peak" + f, _gN, _P, _D, _n, _PartOp, po, _gN, po + _gN);
            if (wantPeak) S.Launch("uf_pmean" + f, _gN, _P, _D, _n, _PartOp, po, _gN, po + 2 * _gN);   // sum P and sum P D: the pulse-averaged B
            _fftOp.Transform(Rt, +1, false);
            if (_mixed) S.Launch("uf_f2d", GLen, _Rf, rate, Len);
            if (_F != null) S.Launch(K("uf_scale_real"), GLen, rate, _F, _n, Len);
            if (_Wo != null) S.Launch(K("uf_scale_real"), GLen, rate, _Wo, _n, Len);
            if (!wantPeak || !read) return double.NaN;
            return PeakAndMean(po);
        }

        /// <summary>Start of the operator partials of peak slot <paramref name="slot"/> (0: the immediate reads) in Part / _PartOp: after the
        /// error partials [0, 2 GLen), 4 _gN each (max P per group, peak per group, sum P, sum P D).</summary>
        private int SlotOffset(int slot) => 2 * GLen + 4 * _gN * slot;

        protected override double Nonlinear(GpuBuffer state, double z, GpuBuffer rate, bool wantPeak) => NonlinearAt(state, z, rate, wantPeak, SlotOffset(0), true);

        protected override void NonlinearToSlot(GpuBuffer state, double z, GpuBuffer rate, int slot) => NonlinearAt(state, z, rate, true, SlotOffset(slot), false);

        protected override void ReadStepPartials(bool withError, int slots)
        {
            int from = SlotOffset(1), end = SlotOffset(slots + 1);
            if (!_mixed) { int s0 = withError ? 0 : from; S.ReadReal(Part, PartHost, s0, end - s0, Single, s0); }   // one buffer, one precision
            else
            {
                if (withError) S.ReadReal(Part, PartHost, 0, 2 * GLen, false, 0);
                S.ReadReal(_PartOp, PartHost, from, end - from, true, from);   // the queue is already drained: no second stall
            }
            for (int s = 1; s <= slots; s++) { SlotPeak[s] = PeakAndMeanOnHost(SlotOffset(s) + _gN); SlotMeanToPeak[s] = LastMeanToPeak; }
        }

        private double NonlinearAt(GpuBuffer state, double z, GpuBuffer rate, bool wantPeak, int po, bool read)
        {
            if (_op) return NonlinearReduced(state, z, rate, wantPeak, po, read);
            double aeff = _p.AreaAt(z), invA = 1.0 / aeff;
            S.Copy(state, 0, _T, 0, 16L * Len);
            if (_Wi != null) S.Launch("uf_scale_real", GLen, _T, _Wi, _n, Len);   // the pseudo-field C (Laegsgaard)
            _fftState.Transform(_T, -1, true);                      // A(t)
            if (_raman > 0)
            {
                S.Launch("uf_env_raman_in", _gN, _T, _n, _p.Scalar ? 1 : 0, _nsig, invA, _C);
                _fftRaman.Transform(_C, +1, false);
                S.Launch("uf_env_raman_mul", C.Groups((long)_n * _nsig), _C, _K, _Kb, _n, _nsig);
                _fftRaman.Transform(_C, -1, true);
            }
            if (_rot > 0)
            {
                // IAnisotropicResponse.Convolve: zero-padded linear convolution in centred time
                S.Launch("uf_rot_in", C.Groups(_m), _T, _n, 1, _n, _p.Scalar ? 1 : 0, invA, _m, _Q);
                _fftRot.Transform(_Q, -1, false);
                S.Launch("uf_rot_mul", C.Groups((long)_m * _nrot), _Q, _Kr, _m, _nrot);
                _fftRot.Transform(_Q, +1, true);
            }
            if (_user != null)
            {
                // extra time-domain responses: U = dn_re + i dn_im per sample (EnvelopeProblem.Nonlinear, ResponseContext)
                int sc = _p.Scalar ? 1 : 0;
                bool useF = _p.Responses.UsesFluence;
                if (useF) S.Launch("uf_fluence", 1, _T, _n, 1, _n, sc, aeff, _dtResp, _Fl);
                double tArr = _p.TArrivalAtStart + _p.ElementCarrierGroupDelay * (z / _p.LengthM);
                S.Launch(_user, _gN, _T, _n, 1, _n, sc, aeff, _tn, tArr, z, _p.LengthM, _p.ResponseOmega0, _lambda0, aeff,
                    _P, _P, _P, 0, 0.0, _Fl, useF ? 1 : 0, _U);
            }
            bool disp = false;
            if (_pl != null)
            {
                // the plasma term (PlasmaResponse.Run): rates in parallel, then the density scan in time order by one work-item
                int K = _pl.Channels;
                int drift = _plLnF != null ? 1 : 0;
                S.Launch("uf_sp_plasma_rate", _gN, _T, _n, _p.Scalar ? 0 : 1, invA, K, _plPrm, _plTab, PlasmaDeviceSpec.TableN, PlasmaDeviceSpec.LnIMin, _pl.DLnI, _plI, _plW,
                    drift, _plLnF ?? _plTab, BirthPhase.TableN, BirthPhase.DLnI, _plDef ?? _plW);
                S.Launch("uf_plasma_scan", 1, _plI, _plW, _n, K, _plDens, _plEnergy, _dtResp, _pl.Drude, _pl.OmegaTauC, _pl.K0, _pl.Sigma, _pl.UMean,
                    _pl.Avalanche ? 1 : 0, _pl.Absorption ? 1 : 0, _pl.RecombinationRatePerS, _pl.RecombinationBetaM3PerS, _pl.InitialDensityM3,
                    _pl.FrequencyResolved ? 1 : 0, _U, _user != null ? 1 : 0, _plD ?? _U, _plIon, _plPeak, drift, _plDef ?? _plW, _pl.DriftCoefficient, _pl.Exponential ? 1 : 0);
                disp = _pl.FrequencyResolved;
            }
            bool anyU = _user != null || _pl != null;
            S.Launch("uf_env_kerr", _gN, _T, _C, _n, _p.Scalar ? 1 : 0, _raman, invA, _p.K0, _p.N2, _p.RamanFraction, _p.DTime,
                _cc0 / aeff, rate, _P, _D, Part, po, _Q, _rot, _m, _U, anyU ? 1 : 0, disp ? _plD : _U, disp ? 1 : 0,
                _p.CubicAnisotropy, _p.CubicAnisotropy != 0 && !_p.Scalar ? _p.K0 * _p.N2 * (1 - _p.RamanFraction) * _p.CubicAnisotropy / aeff : 0.0, _Cu,
                _invSat, _h4, _h6, _invI);
            if (wantPeak) S.Launch("uf_peak", _gN, _P, _D, _n, Part, po, _gN, po + _gN);
            if (wantPeak) S.Launch("uf_pmean", _gN, _P, _D, _n, Part, po, _gN, po + 2 * _gN);   // sum P and sum P D: the pulse-averaged B
            if (_G != null) S.Launch("uf_scale", GLen, rate, 0.5, Len);   // WP K8a: (G M + M G) / 2, the first half under g
            _fftState.Transform(rate, +1, false);
            if (_G != null)
            {
                S.Launch("uf_scale_real", GLen, rate, _G, _n, Len);
                S.Copy(state, 0, _T2, 0, 16L * Len);
                S.Launch("uf_scale_real", GLen, _T2, _G, _n, Len);
                _fftState.Transform(_T2, -1, true);                // F^-1[g A]
                S.Launch("uf_env_kerr_w", _gN, _T, _T2, _n, invA, _p.K0, _p.N2, _R2);
                _fftState.Transform(_R2, +1, false);
                S.Launch("uf_axpy", GLen, rate, 1.0, _R2, rate, Len);
            }
            if (_F != null) S.Launch("uf_scale_real", GLen, rate, _F, _n, Len);
            if (disp)
            {
                // frequency-resolved Drude index: rate += i (omega / c) R(omega) FFT(Dd A) (DispersiveResponses.AddRate)
                S.Launch("uf_plasma_dprod", GLen, _T, _plD, _n, Len, _plP);
                _fftState.Transform(_plP, +1, false);
                S.Launch("uf_plasma_dadd", GLen, rate, _plP, _plS, _n, Len);
            }
            if (_Wo != null) S.Launch("uf_scale_real", GLen, rate, _Wo, _n, Len);   // the output weight, on every term
            if (!wantPeak || !read) return double.NaN;
            return PeakAndMean(po);
        }


        protected override bool ReportsMean => true;

        /// <summary>Reads the per-group peaks (uf_peak) and sums (uf_pmean) in one transfer: returns k0 x the peak index change and sets
        /// <see cref="DeviceStepper.LastMeanToPeak"/> = (sum P D / sum P) / peak, as EnvelopeProblem.PeakIndexChange does on the CPU.</summary>
        private double PeakAndMean(int po)
        {
            S.ReadReal(_PartOp, PartHost, po + _gN, 3 * _gN, _op, po + _gN);
            return PeakAndMeanOnHost(po + _gN);
        }

        /// <summary>The peak and the mean-to-peak ratio from the partials already in <see cref="DeviceStepper.PartHost"/> at <paramref name="at"/>
        /// (peak per group, sum P, sum P D).</summary>
        private double PeakAndMeanOnHost(int at)
        {
            double pk = 0, sp = 0, spd = 0;
            for (int g = 0; g < _gN; g++) { pk = Math.Max(pk, PartHost[at + g]); sp += PartHost[at + _gN + g]; spd += PartHost[at + 2 * _gN + g]; }
            LastMeanToPeak = pk > 0 && sp > 0 ? spd / sp / pk : 0;
            return _p.K0 * pk;
        }

        public override void Dispose()
        {
            if (_pl != null && _plPeak != null && _pl.ReportPeakDensity != null)
            {
                try { var pk = new double[1]; S.Read(_plPeak, pk); _pl.ReportPeakDensity(pk[0]); } catch { }
            }
            _fftState?.Dispose(); _fftRaman?.Dispose(); _fftRot?.Dispose(); if (_mixed) _fftOp?.Dispose();
            base.Dispose();
        }
    }
}
