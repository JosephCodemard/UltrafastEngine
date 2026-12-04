// Measurement.cs -- what instruments would report for a coating, and the minimum-phase completion of a reflectance table (coatings plugin, WP K5).
//
// Main entry points
//   Measurement.GaussianSmooth(y, step, fwhmSamples)         Gaussian smoothing of a uniformly sampled real curve (edges renormalised).
//   Measurement.Emulate(stack, theta, p, wavelengthsM, spec) spectrophotometer R(lambda), T(lambda) at a resolution; white-light interferometer GD and GDD
//                                                            after a time-domain phase-retrieval window and optional smoothing.
//   KramersKronig.MinimumPhase(omega, ln|r|)                 phase of a minimum-phase (causal, no zeros in the upper half plane) response from its magnitude.
//
// Interferometer model: the retrieval keeps the part of the spectral interferogram within +-window of the main delay. In the spectral domain that is a
// convolution of the complex reflection r(omega) with the Fourier transform of the (Gaussian, amplitude FWHM = windowFs) window; the retrieved phase is the phase
// of the smoothed r. Features of r narrower than 1/window are averaged out; a pure delay (linear phase) is returned unchanged.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Plugins.Coatings
{
    public sealed class MeasurementSpec
    {
        /// <summary>Spectrophotometer resolution (FWHM of a Gaussian slit function in wavelength), m; 0 = ideal.</summary>
        public double ResolutionM;
        /// <summary>Phase-retrieval window of the white-light interferometer: FWHM of the Gaussian amplitude window in time, s; 0 or infinity = ideal.</summary>
        public double WindowS;
        /// <summary>Extra Gaussian smoothing (FWHM, m) applied to the retrieved group delay and GDD curves.</summary>
        public double SmoothingM;
    }

    public sealed class MeasurementResult
    {
        public double[] WavelengthsM, ReflectanceIdeal, ReflectanceMeasured, TransmittanceMeasured, GdIdealS, GddIdealS2, GdMeasuredS, GddMeasuredS2;
    }

    public static class Measurement
    {
        private const double C = PhysicalConstants.SpeedOfLightMPerS;

        /// <summary>Gaussian smoothing of a uniformly sampled curve; the kernel is truncated at 6 sigma and renormalised at the edges.</summary>
        public static double[] GaussianSmooth(double[] y, double fwhmSamples)
        {
            if (!(fwhmSamples > 0)) return (double[])y.Clone();
            double sigma = fwhmSamples / (2 * Math.Sqrt(2 * Math.Log(2)));
            int half = (int)Math.Ceiling(6 * sigma);
            var k = new double[2 * half + 1];
            for (int i = -half; i <= half; i++) k[i + half] = Math.Exp(-0.5 * i * i / (sigma * sigma));
            var o = new double[y.Length];
            for (int i = 0; i < y.Length; i++)
            {
                double acc = 0, w = 0;
                for (int j = Math.Max(0, i - half); j <= Math.Min(y.Length - 1, i + half); j++) { double kk = k[j - i + half]; acc += kk * y[j]; w += kk; }
                o[i] = acc / w;
            }
            return o;
        }

        public static Complex[] GaussianSmooth(Complex[] y, double fwhmSamples)
        {
            var re = GaussianSmooth(y.Select(z => z.Real).ToArray(), fwhmSamples);
            var im = GaussianSmooth(y.Select(z => z.Imaginary).ToArray(), fwhmSamples);
            return re.Select((v, i) => new Complex(v, im[i])).ToArray();
        }

        /// <summary>The fine uniform omega grid on which an instrument is emulated (shared by <see cref="Emulate"/> and the fast evaluator of <c>coatings.fit_stack</c>).</summary>
        public sealed class Grid
        {
            public double[] Omega; public double Step, WMid, SlitW, SigmaW; public MeasurementSpec Spec; public double[] WavelengthsM;
        }

        public static Grid MakeGrid(double[] wavelengthsM, MeasurementSpec spec)
        {
            double lmin = wavelengthsM.Min(), lmax = wavelengthsM.Max();
            // fine uniform grid in omega (the interferometer works in omega); the spectrophotometer smoothing converts its slit width to omega at each point
            double wLo = 2 * Math.PI * C / lmax, wHi = 2 * Math.PI * C / lmin, wMid = 0.5 * (wLo + wHi);
            double sigmaW = spec.WindowS > 0 && !double.IsInfinity(spec.WindowS) ? 1.0 / (spec.WindowS / (2 * Math.Sqrt(2 * Math.Log(2)))) : 0;   // sigma_omega = 1 / sigma_t
            double slitW = spec.ResolutionM > 0 ? spec.ResolutionM * wMid * wMid / (2 * Math.PI * C) : 0;       // FWHM in omega
            double pad = 4 * Math.Max(sigmaW, slitW / 2.355) + 1e-30; pad = Math.Max(pad, 0) ;
            double step = (wHi - wLo) / 800.0;
            if (slitW > 0) step = Math.Min(step, slitW / 8);
            if (sigmaW > 0) step = Math.Min(step, sigmaW / 6);
            step = Math.Min(step, (wHi - wLo) / 200.0);
            int n = (int)Math.Ceiling((wHi - wLo + 2 * pad) / step) + 1;
            if (n > 400000) throw new JsonException("emulate_measurement: the requested resolution needs " + n + " points; widen the wavelength range or the resolution.");
            double w0 = wLo - pad;
            var w = new double[n];
            for (int i = 0; i < n; i++) w[i] = w0 + i * step;
            return new Grid { Omega = w, Step = step, WMid = wMid, SlitW = slitW, SigmaW = sigmaW, Spec = spec, WavelengthsM = wavelengthsM };
        }

        public static MeasurementResult Emulate(Stack s, double thetaRad, bool p, double[] wavelengthsM, MeasurementSpec spec)
        {
            var g = MakeGrid(wavelengthsM, spec); int n = g.Omega.Length;
            var r = new Complex[n]; var R = new double[n]; var Tt = new double[n];
            for (int i = 0; i < n; i++)
            {
                double w = g.Omega[i];
                var sol = StackAnalysis.Solve(s, w, StackAnalysis.Xi(s, w, thetaRad), p);
                r[i] = sol.R; R[i] = sol.Reflectance; Tt[i] = sol.Transmittance;
            }
            return Process(g, r, R, Tt);
        }

        /// <summary>What the instruments report from r, R and T on the grid (<paramref name="T"/> may be null: the transmittance is then not computed).</summary>
        public static MeasurementResult Process(Grid g, Complex[] r, double[] R, double[] T)
        {
            var spec = g.Spec; double step = g.Step, slitW = g.SlitW, sigmaW = g.SigmaW; var w = g.Omega; var wavelengthsM = g.WavelengthsM;
            // ideal GD / GDD from the complex phase differences
            double[] gd0 = GdFrom(r, step), gdd0 = GddFrom(r, step);
            // spectrophotometer: Gaussian slit in omega (the slit is narrow compared with the band, so omega and lambda smoothing agree to second order)
            double[] Rm = spec.ResolutionM > 0 ? GaussianSmooth(R, slitW / step) : R;
            double[] Tm = T == null ? null : spec.ResolutionM > 0 ? GaussianSmooth(T, slitW / step) : T;
            // interferometer: complex r smoothed with the window kernel
            var rm = sigmaW > 0 ? GaussianSmooth(r, sigmaW * 2 * Math.Sqrt(2 * Math.Log(2)) / step) : r;
            double[] gd1 = GdFrom(rm, step), gdd1 = GddFrom(rm, step);
            if (spec.SmoothingM > 0)
            {
                double fw = spec.SmoothingM * g.WMid * g.WMid / (2 * Math.PI * C) / step;
                gd1 = GaussianSmooth(gd1, fw); gdd1 = GaussianSmooth(gdd1, fw);
            }
            var res = new MeasurementResult { WavelengthsM = wavelengthsM };
            double[] At(double[] y) => wavelengthsM.Select(l => Interp(w, y, 2 * Math.PI * C / l)).ToArray();
            res.ReflectanceIdeal = At(R); res.ReflectanceMeasured = At(Rm); res.TransmittanceMeasured = Tm == null ? null : At(Tm);
            res.GdIdealS = At(gd0); res.GddIdealS2 = At(gdd0); res.GdMeasuredS = At(gd1); res.GddMeasuredS2 = At(gdd1);
            return res;
        }

        private static double Arg(Complex z) => Math.Atan2(z.Imaginary, z.Real);
        private static double[] GdFrom(Complex[] r, double h)
        {
            var o = new double[r.Length];
            for (int i = 1; i < r.Length - 1; i++) o[i] = Arg(r[i + 1] / r[i - 1]) / (2 * h);
            if (r.Length > 2) { o[0] = o[1]; o[r.Length - 1] = o[r.Length - 2]; }
            return o;
        }
        private static double[] GddFrom(Complex[] r, double h)
        {
            var o = new double[r.Length];
            for (int i = 1; i < r.Length - 1; i++) o[i] = Arg(r[i + 1] * r[i - 1] / (r[i] * r[i])) / (h * h);
            if (r.Length > 2) { o[0] = o[1]; o[r.Length - 1] = o[r.Length - 2]; }
            return o;
        }
        /// <summary>Linear interpolation on an ascending uniform grid.</summary>
        public static double Interp(double[] x, double[] y, double xv)
        {
            if (xv <= x[0]) return y[0];
            if (xv >= x[x.Length - 1]) return y[y.Length - 1];
            double f = (xv - x[0]) / (x[1] - x[0]); int i = (int)f; if (i >= x.Length - 1) i = x.Length - 2;
            double t = f - i; return y[i] * (1 - t) + y[i + 1] * t;
        }
    }

    public static class KramersKronig
    {
        /// <summary>
        /// Phase of the minimum-phase response with |r| = exp(g): phi(omega) = -(2 omega / pi) PV int_0^inf g(omega') / (omega'^2 - omega^2) d omega'
        /// (physics convention exp(-i omega t); r(-omega) = r*(omega)). <paramref name="g"/> = ln|r| is sampled on an ascending UNIFORM grid; outside it
        /// g = 0 is assumed (|r| = 1). The principal value is taken by subtraction, so no grid point is skipped.
        /// </summary>
        public static double[] MinimumPhase(double[] omega, double[] g)
        {
            int n = omega.Length; double h = omega[1] - omega[0];
            double a = omega[0], b = omega[n - 1];
            var phi = new double[n];
            for (int i = 0; i < n; i++)
            {
                double w = omega[i], gi = g[i];
                double gp = i == 0 ? (g[1] - g[0]) / h : i == n - 1 ? (g[n - 1] - g[n - 2]) / h : (g[i + 1] - g[i - 1]) / (2 * h);
                double sum = 0;
                for (int j = 0; j < n; j++)
                {
                    double f;
                    if (j == i) f = gp / (2 * w);
                    else { double wj = omega[j]; f = (g[j] - gi) / (wj * wj - w * w); }
                    double wt = (j == 0 || j == n - 1) ? 0.5 : 1.0;
                    sum += wt * f * h;
                }
                double pv = (Math.Log(Math.Max(Math.Abs(b - w), 0.5 * h) / (b + w)) - Math.Log(Math.Max(Math.Abs(w - a), 0.5 * h) / (a + w))) / (2 * w);   // PV int_a^b d omega' / (omega'^2 - omega^2)
                double integral = sum + gi * pv;
                phi[i] = -2 * w / Math.PI * integral;
            }
            return phi;
        }
    }
}
