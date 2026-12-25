// LabModulationStepCap.cs -- the adaptive step limit of a time-domain response that depends on lab time (docs/reference/nonlinear.md#steppers).
//
// A response that reads t_lab (a time-modulated index, a pump fixed in the lab) is a function of T + t_arrival(z) in the frame of the pulse,
// with d t_arrival / dz = g = n_g / c. Its component at frequency Omega therefore turns along the element at Omega g, whatever the field does:
// a 60 THz modulation in fused silica turns at 1.8e6 rad/m (a period of 3.4 um).
//
// The embedded error estimate of the ERK4(3)-IP step does not see this turning at any step size. For a drive that depends on z and not on
// the state, the stages k4 and k5 are equal and the estimate a4 - a3 = h/30 (5 k4 - 2 k4 - 3 k5) is zero; what the step makes of the drive
// is Simpson's rule (weights 1/6, 2/3, 1/6 at 0, h/2, h), whose error the estimate never measures. A 0.2 mm silica plate with a 60 THz
// modulation of 2e-5 accepted 4 steps of 6e-5 m at a tolerance of 1e-6 and ended 7e-3 from its converged field, its sidebands 42 dB too
// strong; with steps that only sampled the turning (Omega g h <= pi, the rule of Steppers.MismatchCap) it still ended 2e-7 away at a
// tolerance of 1e-10 (221 steps, ten times the tolerance per step).
//
// So the step is sized from the quadrature error itself. The response, evaluated on the state A at z, is split by frequency,
// dn(T) = sum_k D_k e^(i Omega_k T); the step integrates each part of the drive N_k = i (omega / c) F[D_k e^(i Omega_k T) A] with the
// relative error eps(x_k) = (1 + 4 e^(i x/2) + e^(i x)) / 6 - (e^(i x) - 1) / (i x), x_k = Omega_k g h (about x^4 / 2880 for small x, at most
// 1 + 2 / pi). The error of the step is then h ||(omega / c) F[dn_eps A]|| with dn_eps = sum_k eps(x_k) D_k e^(i Omega_k T), computed with
// two transforms, and the cap is the longest h for which it is at most tolerance x ||A||, the local error the step accepts from its own
// truncation. Only dn where the pulse has power counts, so weak parts far out do not limit the step. A modulation that does not fit the window
// jumps at its edges, and split up in frequency that jump would ring through the whole window (at the pulse dn is smooth in z): the outer
// eighths of the window are tapered off (cos^2) before the split, and their part of the drive is counted at the largest error, 1 + 2 / pi.
// The split treats the response as periodic in the window, which holds while the step's shift g h stays within an eighth of the window.
// A longer step (a slow change over a long element) reads the response where the light meets it, with the lab time shifted by up to g h,
// and compares Simpson's rule with a composite rule that is refined until the error settles: a lab time ramp, which Simpson's rule
// integrates exactly, then sets no limit, where the periodic split would see a sawtooth wrapping round the window.
//
//   static class LabModulation
//     static IReadOnlyList<ITimeDomainResponse> Of(IEnumerable<ITimeDomainResponse> responses)   those that read lab time (ILabTimeResponse)
//     static double StepCap(Complex[] dn, Complex[][] fields, double[] rateWeightPerM, double dtS, double labSPerM, double tolerance, double maxStepM)
//     sealed class Prepared        the split at one state: Prepared(dn or dnAtShift, fields, rateWeightPerM, dtS, labSPerM); double Error(double h);
//                                  double Cap(double tolerance, double maxStepM, double startM = NaN)
//     static Complex SimpsonError(double x)                                                     eps(x) above
//
// Used by EnvelopeProblem.LabModulationStepCap and FieldProblem.LabModulationStepCap (Physics/Nonlinear.cs), through
// StepperSettings.StateStepCap (Engine/Executor.cs), on the CPU and the device steppers alike.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Models;
using UltrafastEngine.Numerics;

namespace UltrafastEngine.Physics
{
    /// <summary>The step limit of time-domain responses that depend on lab time (see the file header).</summary>
    public static class LabModulation
    {
        /// <summary>False switches the cap off (for the tests that show what it guards against; internal, never set by a run).</summary>
        internal static bool Enabled = true;

        /// <summary>The responses that may depend on lab time (<see cref="ILabTimeResponse.DependsOnLabTime"/>).</summary>
        public static IReadOnlyList<ITimeDomainResponse> Of(IEnumerable<ITimeDomainResponse> responses)
            => responses?.Where(r => r is ILabTimeResponse l && l.DependsOnLabTime).ToList() ?? new List<ITimeDomainResponse>();

        /// <summary>The largest error of Simpson's rule on a turning drive, relative to |N| h (x &gt;= pi).</summary>
        public const double UnsampledError = 1 + 2 / Math.PI;

        /// <summary>The relative error of Simpson's rule (the ERK4 stages) on a drive e^(i K z) over a step h, x = K h: the rule's
        /// (1 + 4 e^(i x/2) + e^(i x)) / 6 minus the exact mean (e^(i x) - 1) / (i x).</summary>
        public static Complex SimpsonError(double x)
        {
            double ax = Math.Abs(x);
            if (ax < 1e-2) return new Complex(-Math.Pow(x, 4) / 2880, 0);   // the leading term (cancellation below)
            var e1 = Complex.Exp(new Complex(0, x)); var eh = Complex.Exp(new Complex(0, 0.5 * x));
            return (1 + 4 * eh + e1) / 6 - (e1 - 1) / new Complex(0, x);
        }

        /// <summary>
        /// The longest adaptive step whose Simpson error on the lab-time responses stays within the tolerance (file header); infinity when
        /// nothing turns. One-off form of <see cref="Prepared"/>.
        /// </summary>
        public static double StepCap(Complex[] dn, Complex[][] fields, double[] rateWeightPerM, double dtS, double labSPerM, double tolerance, double maxStepM)
            => new Prepared(dn, fields, rateWeightPerM, dtS, labSPerM).Cap(tolerance, maxStepM);

        /// <summary>As above, with the responses as a function of a lab-time shift (s), for steps longer than the window allows.</summary>
        public static double StepCap(Func<double, Complex[]> dnAtShift, Complex[][] fields, double[] rateWeightPerM, double dtS, double labSPerM, double tolerance, double maxStepM)
            => new Prepared(dnAtShift, fields, rateWeightPerM, dtS, labSPerM).Cap(tolerance, maxStepM);

        /// <summary>The split of the lab-time responses at one state, from which caps for any tolerance follow (the steppers ask twice per
        /// step: the full budget on the end state of a step, the safety fraction of it once the step is accepted).</summary>
        public sealed class Prepared
        {
            private readonly int _n;
            private readonly Complex[] _spec;
            private readonly Complex[][] _fields;
            private readonly double[] _w;
            private readonly double _normA, _restRate, _dOmega, _g;
            private readonly Dictionary<double, double> _errors = new Dictionary<double, double>();
            private readonly bool _none;
            private readonly Func<double, Complex[]> _atShift;
            private readonly Dictionary<double, Complex[]> _shifted = new Dictionary<double, Complex[]>();
            private readonly double _window;

            /// <param name="dnAtShift">The responses at the state with the lab time shifted by s (s): dnAtShift(0) is dn at z, dnAtShift(g x)
            /// what the same light meets x further along. Steps whose shift g h exceeds an eighth of the window are judged from it (the periodic
            /// split would wrap the response round the window).</param>
            public Prepared(Func<double, Complex[]> dnAtShift, Complex[][] fields, double[] rateWeightPerM, double dtS, double labSPerM)
                : this(dnAtShift(0), fields, rateWeightPerM, dtS, labSPerM)
            {
                _atShift = dnAtShift;
            }

            /// <param name="dn">Index change of the lab-time responses on the time grid (centred order), re + i im, at the state.</param>
            /// <param name="fields">The state on the same grid, per component (complex envelope, or the real field as complex numbers).</param>
            /// <param name="rateWeightPerM">Per frequency bin (centred order): the weight w of the drive i w F[dn A] (omega / c, times any
            /// factor of the rate), 0 for bins that are not propagated. The state norm is taken over the bins with w &gt; 0.</param>
            /// <param name="dtS">Time step of the grid (s).</param>
            /// <param name="labSPerM">d t_lab / dz at fixed co-moving time (s/m): the element's carrier group delay over its length.</param>
            public Prepared(Complex[] dn, Complex[][] fields, double[] rateWeightPerM, double dtS, double labSPerM)
            {
                int n = _n = dn.Length; _fields = fields; _w = rateWeightPerM; _g = labSPerM; _window = n * dtS;
                _none = n < 2 || !(labSPerM > 0) || !(dtS > 0) || dn.All(v => v == Complex.Zero);
                if (_none) return;
                double normA2 = 0;
                foreach (var f in fields)
                {
                    var fa = SpectralTransform.TimeToFreq(f);
                    for (int j = 0; j < n; j++) if (rateWeightPerM[j] > 0) normA2 += fa[j].Real * fa[j].Real + fa[j].Imaginary * fa[j].Imaginary;
                }
                if (!(normA2 > 0)) { _none = true; return; }
                _normA = Math.Sqrt(normA2);
                // taper the outer eighths of the window; their part of the drive is counted at the largest error
                int edge = Math.Max(1, n / 8);
                var inner = new Complex[n]; var outer = new Complex[n];
                for (int i = 0; i < n; i++)
                {
                    int d = Math.Min(i, n - 1 - i);
                    double w = d >= edge ? 1 : Math.Pow(Math.Sin(0.5 * Math.PI * d / edge), 2);
                    inner[i] = w * dn[i]; outer[i] = (1 - w) * dn[i];
                }
                _restRate = UnsampledError * DriveNorm(outer);
                _spec = SpectralTransform.TimeToFreq(inner);   // centred: bin j at (j - n/2) dOmega
                _dOmega = 2 * Math.PI / (n * dtS);
            }

            // ||w F[x A]|| / ||A|| summed over the components
            private double DriveNorm(Complex[] x)
            {
                double s = 0;
                foreach (var f in _fields)
                {
                    var p = new Complex[_n];
                    for (int i = 0; i < _n; i++) p[i] = x[i] * f[i];
                    var fp = SpectralTransform.TimeToFreq(p);
                    for (int j = 0; j < _n; j++) { double w = _w[j]; if (w > 0) s += w * w * (fp[j].Real * fp[j].Real + fp[j].Imaginary * fp[j].Imaginary); }
                }
                return Math.Sqrt(s) / _normA;
            }

            private Complex[] Shifted(double sh)
            {
                if (!_shifted.TryGetValue(sh, out var d)) { d = _atShift(sh); _shifted[sh] = d; }
                return d;
            }

            /// <summary>The error bound of a step <paramref name="h"/> (m), relative to ||A||.</summary>
            public double Error(double h)
            {
                if (_none) return 0;
                if (_errors.TryGetValue(h, out var v)) return v;
                if (_atShift != null && _g * h > _window / 8)
                {
                    // a long step: the light meets the response a lab time g h further on, beyond what the window shows, so the response is
                    // read there (dnAtShift) and Simpson's rule is compared with a composite rule over M intervals, M doubled until the error
                    // it gives settles (to 10 %, at most 256 intervals)
                    Complex[] Simpson(int m, int k0, int k1, int k2)
                    {
                        Complex[] a = Shifted(_g * h * k0 / m), b = Shifted(_g * h * k1 / m), c = Shifted(_g * h * k2 / m);
                        var r = new Complex[_n];
                        for (int i = 0; i < _n; i++) r[i] = (a[i] + 4 * b[i] + c[i]) / 6;
                        return r;
                    }
                    var rule = Simpson(2, 0, 1, 2);
                    double last = double.NaN;
                    for (int m = 8; m <= 256; m *= 2)
                    {
                        var mean = new Complex[_n];
                        for (int k = 0; k < m; k += 2)
                        {
                            var part = Simpson(m, k, k + 1, k + 2);
                            for (int i = 0; i < _n; i++) mean[i] += part[i] * (2.0 / m);
                        }
                        var err = new Complex[_n];
                        for (int i = 0; i < _n; i++) err[i] = rule[i] - mean[i];
                        double now = h * DriveNorm(err);
                        bool settled = !double.IsNaN(last) && Math.Abs(now - last) <= Math.Max(0.1 * now, 1e-15);   // 1e-15: rounding, far below any tolerance
                        last = now;
                        if (settled) break;
                    }
                    _errors[h] = last;
                    return last;
                }
                var q = new Complex[_n];
                for (int j = 0; j < _n; j++) if (_spec[j] != Complex.Zero) q[j] = SimpsonError((j - _n / 2) * _dOmega * _g * h) * _spec[j];
                v = h * (DriveNorm(SpectralTransform.FreqToTime(q)) + _restRate);
                _errors[h] = v;
                return v;
            }

            /// <summary>The longest step (m) whose error bound is within <paramref name="tolerance"/>; infinity when nothing turns or when the
            /// whole <paramref name="maxStepM"/> is admissible. <paramref name="startM"/>: where the search starts (the last cap; NaN: the
            /// step that samples every bin).</summary>
            public double Cap(double tolerance, double maxStepM, double startM = double.NaN)
            {
                if (_none || !(tolerance > 0) || !(maxStepM > 0)) return double.PositiveInfinity;
                // the error grows as h^5 while every part is sampled and as h beyond: a few secant steps in log h on that law, then the result
                // is checked, and shortened until it holds (the cap is a step the error bound admits, not an estimate of one)
                double hTry = Math.Min(maxStepM, startM > 0 ? startM : Math.PI / (_n / 2 * _dOmega * _g));
                double e = Error(hTry);
                if (!(e > 0)) return double.PositiveInfinity;
                if (hTry >= maxStepM && e <= tolerance) return double.PositiveInfinity;
                for (int it = 0; it < 8; it++)
                {
                    double ratio = tolerance / e;
                    if (ratio > 0.8 && ratio <= 1) break;
                    double h = Math.Min(maxStepM, hTry * Math.Pow(ratio, 0.2));   // the h^5 law: exact while every part is sampled, short of the target beyond
                    if (h == hTry) break;
                    hTry = h; e = Error(hTry);
                    if (hTry >= maxStepM && e <= tolerance) return double.PositiveInfinity;
                }
                for (int it = 0; it < 40 && e > tolerance; it++) { hTry *= Math.Pow(Math.Max(0.5, tolerance / e), 0.2) * 0.98; e = Error(hTry); }
                return hTry;
            }
        }

        /// <summary>The last <see cref="Prepared"/> split of one problem, keyed by the state array, its position and a probe of its content (the
        /// steppers ask for the cap of the same state twice), and the last cap, where the next search starts. Thread-safe.</summary>
        public sealed class Cache
        {
            private readonly object _lock = new object();
            private Complex[] _state; private double _z; private Complex _probe; private Prepared _prepared;
            private double _last = double.NaN;

            private static Complex Probe(Complex[] s) => s.Length == 0 ? Complex.Zero : s[s.Length / 2 + (s.Length > 1 ? 1 : 0)] + s[s.Length - 1];

            /// <summary>The cap for <paramref name="state"/> at <paramref name="z"/>; <paramref name="prepare"/> builds the split when it is not cached.</summary>
            public double Cap(Complex[] state, double z, Func<Prepared> prepare, double tolerance, double maxStepM)
            {
                Prepared p;
                double start;
                lock (_lock)
                {
                    p = ReferenceEquals(state, _state) && z == _z && Probe(state) == _probe ? _prepared : null;
                    start = _last;
                }
                if (p == null)
                {
                    p = prepare();
                    lock (_lock) { _state = state; _z = z; _probe = Probe(state); _prepared = p; }
                }
                double c = p.Cap(tolerance, maxStepM, start);
                if (!double.IsInfinity(c)) lock (_lock) _last = c;
                return c;
            }
        }
    }
}
