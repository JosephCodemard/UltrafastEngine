// The dispersive solver of the "bidirectional" element ("dispersion": "full"): split-step in z with an exact linear S-matrix per
// segment and frequency, and the two-point boundary-value problem solved by repeated backward and forward sweeps.
//
//   static class SpectralBidirectional
//       SpectralResult Solve(SpectralSetup s, int nodes)      one solve on `nodes` segments (nodes + 1 planes)
//       int AutoNodes(...) is in Bidirectional.cs, which also does the Richardson step
//
// Equations (spectra per lab frequency w = w_ref + W, D(W) = k(w) - k0, phi(z) = 2 k0 z - theta(z)):
//    dF/dz = i D F + i kappa(z) e^{-i phi} B + FT{ i g (|a_f|^2 + 2 |a_b|^2) a_f }
//   -dB/dz = i D B + i kappa(z) e^{+i phi} F + FT{ i g (|a_b|^2 + 2 |a_f|^2) a_b }
// Both waves are stored times e^{-i W z / v}, so at a plane both time series are at the same laboratory time (cross-phase modulation is
// pointwise) and the forward pulse stays still. A segment is linear: with F = f e^{-i phi/2}, B = b e^{i phi/2} and phi linear over a
// sub-section, d[f, b]/dz = [[i s, i kappa], [-i kappa, -i s]] [f, b] with s = k(w) - pi / period, which is solved in closed form; the
// sub-sections are joined by the Redheffer star product. The Kerr effect is a phase kick on each wave at every plane (weight dz,
// dz / 2 at the faces). The backward sweep builds B = rho F + eta (Riccati recursion, stable because |rho| < 1), the forward sweep
// then propagates F from the front face.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using UltrafastEngine.Models;
using UltrafastEngine.Numerics;

namespace UltrafastEngine.Engine
{
    /// <summary>What the dispersive solver needs, per frequency bin where it says so.</summary>
    internal sealed class SpectralSetup
    {
        public double LengthM, K0, Gamma;
        /// <summary>k(w) - k0 and W / v, per bin.</summary>
        public double[] D, FrameK;
        /// <summary>Face amplitude reflectances seen from inside and transmissions, per bin.</summary>
        public double[] Rf, Rb, Tf, Tb;
        /// <summary>The input at the front face and the counter pulse at the back face (null: none), as grid spectra.</summary>
        public Complex[] Input, Counter;
        /// <summary>Null: no grating.</summary>
        public BraggProfile Grating;
        public bool UniformGrating;
        public CancellationToken Cancel;
        public Action<double> Progress;
    }

    internal sealed class SpectralResult
    {
        public Complex[] Transmitted, Reflected;
        public double BIntegralRad, PeakPowerW, LastChange;
        public int Iterations;
        public bool Converged;
    }

    internal static class SpectralBidirectional
    {
        public const int MaxIterations = 200;
        private const double Tolerance = 1e-12;

        private static double Sq(Complex z) => z.Real * z.Real + z.Imaginary * z.Imaginary;

        /// <summary>The S-matrices of the segments: forward out = t F + rR B, backward out = rL F + tp B.</summary>
        private sealed class Segments
        {
            private readonly Complex[][] _t, _rl, _rr, _tp;
            private readonly double _turn;   // uniform grating: phase 2 delta dz gained by the reflections from one segment to the next
            private readonly int _stored;

            public Segments(SpectralSetup s, int nodes)
            {
                double h = s.LengthM / nodes;
                var g = s.Grating;
                _stored = g == null || s.UniformGrating ? 1 : nodes;
                _turn = g != null && s.UniformGrating ? 2 * g.Detuning(0, s.K0) * h : 0;
                _t = new Complex[_stored][]; _rl = new Complex[_stored][]; _rr = new Complex[_stored][]; _tp = new Complex[_stored][];
                for (int k = 0; k < _stored; k++) Build(s, k, h);
            }

            private void Build(SpectralSetup s, int k, double h)
            {
                int n = s.D.Length;
                var t = _t[k] = new Complex[n]; var rl = _rl[k] = new Complex[n]; var rr = _rr[k] = new Complex[n]; var tp = _tp[k] = new Complex[n];
                var g = s.Grating;
                if (g == null)
                {
                    for (int i = 0; i < n; i++)
                    {
                        t[i] = Complex.FromPolarCoordinates(1, (s.D[i] - s.FrameK[i]) * h);
                        tp[i] = Complex.FromPolarCoordinates(1, (s.D[i] + s.FrameK[i]) * h);
                    }
                    return;
                }
                // sub-sections short enough for the coupling, the chirp and the apodisation
                double step = double.PositiveInfinity;
                if (g.MaxKappa > 0) step = 1 / g.MaxKappa;
                if (!s.UniformGrating)
                {
                    if (g.MaxDetuningRate > 0) step = Math.Min(step, Math.Sqrt(1e-4 / g.MaxDetuningRate));
                    if (g.MaxSlopeRatio > 0) step = Math.Min(step, 1e-3 / g.MaxSlopeRatio);
                }
                double count = Math.Max(1, Math.Ceiling(h / step));
                if (count * n > 2e9)
                    throw new ModelException(string.Format(CultureInfo.InvariantCulture, "the grating needs {0:G3} sub-sections per segment for {1} frequencies, too many for the dispersive solver; use a coarser grid (grid.n), a shorter or less strongly chirped grating, or dispersion \"none\".", count, n));
                int sub = (int)count;
                double hs = h / sub;
                var kappa = new double[sub]; var delta = new double[sub];
                var common = new Complex[sub]; var pa = new Complex[sub]; var pb = new Complex[sub];
                for (int j = 0; j < sub; j++)
                {
                    double zc = k * h + (j + 0.5) * hs;
                    kappa[j] = g.Kappa(zc); delta[j] = g.Detuning(zc, s.K0);
                    double phi = g.Phi(zc, s.K0) % (2 * Math.PI);
                    common[j] = Complex.FromPolarCoordinates(1, -delta[j] * hs);
                    pa[j] = Complex.FromPolarCoordinates(1, phi - delta[j] * hs);     // e^{+i phi} at the start
                    pb[j] = Complex.FromPolarCoordinates(1, -(phi + delta[j] * hs));  // e^{-i phi} at the end
                }
                Parallel.For(0, n, new ParallelOptions { MaxDegreeOfParallelism = ParallelismSettings.MaxDegreeOfParallelism, CancellationToken = s.Cancel }, i =>
                {
                    Complex at = Complex.One, atp = Complex.One, arl = Complex.Zero, arr = Complex.Zero;
                    for (int j = 0; j < sub; j++)
                    {
                        double kc = kappa[j], sigma = s.D[i] + delta[j], s2 = kc * kc - sigma * sigma, c, sn;
                        if (s2 > 0) { double w = Math.Sqrt(s2); c = Math.Cosh(w * hs); sn = Math.Sinh(w * hs) / w; }
                        else { double w = Math.Sqrt(-s2); c = Math.Cos(w * hs); sn = w == 0 ? hs : Math.Sin(w * hs) / w; }
                        var inv = 1 / new Complex(c, -sigma * sn);                      // 1 / T22
                        var st = common[j] * inv;
                        var cross = new Complex(0, kc * sn) * inv;                      // T12 / T22 = -T21 / T22
                        var srr = cross * pb[j];
                        var srl = cross * pa[j];
                        var den = 1 / (1 - arr * srl);
                        var nt = st * at * den;
                        var nrl = arl + atp * srl * at * den;
                        var nrr = srr + st * arr * st * den;
                        atp = atp * st * den;
                        at = nt; arl = nrl; arr = nrr;
                    }
                    var frame = Complex.FromPolarCoordinates(1, -s.FrameK[i] * h);
                    t[i] = at * frame; tp[i] = atp * Complex.Conjugate(frame); rl[i] = arl; rr[i] = arr;
                });
            }

            /// <summary>The matrices of segment k; the reflections carry the factors sl and sr.</summary>
            public void Get(int k, out Complex[] t, out Complex[] rl, out Complex[] rr, out Complex[] tp, out Complex sl, out Complex sr)
            {
                int i = _stored == 1 ? 0 : k;
                t = _t[i]; rl = _rl[i]; rr = _rr[i]; tp = _tp[i];
                sl = _stored == 1 && _turn != 0 ? Complex.FromPolarCoordinates(1, (_turn * k) % (2 * Math.PI)) : Complex.One;
                sr = Complex.Conjugate(sl);
            }
        }

        /// <summary>The larger of two values, NaN if either is (Math.Max does not promise that on every runtime: Mono).</summary>
        private static double MaxKeepingNaN(double max, double value) => double.IsNaN(value) || value > max ? value : max;

        /// <summary>Adds the Kerr phase g w (|a|^2 + 2 |other|^2) to a wave at a plane: returns the change of its spectrum and records |a|^2.</summary>
        private static void Kick(Complex[] spectrum, Complex[] work, double[] own, double[] other, double gammaW, Complex[] increment)
        {
            Array.Copy(spectrum, work, work.Length);
            SpectralTransform.FreqToTimeInPlace(work);
            for (int i = 0; i < work.Length; i++)
            {
                own[i] = Sq(work[i]);
                double phase = gammaW * (own[i] + 2 * other[i]);
                work[i] *= new Complex(Math.Cos(phase), Math.Sin(phase));
            }
            SpectralTransform.TimeToFreqInPlace(work);
            for (int i = 0; i < work.Length; i++) increment[i] = work[i] - spectrum[i];
        }

        private static T[][] Planes<T>(int planes, int n)
        {
            var a = new T[planes][];
            for (int k = 0; k < planes; k++) a[k] = new T[n];
            return a;
        }

        public static SpectralResult Solve(SpectralSetup s, int nodes)
        {
            int n = s.D.Length, m = nodes;
            double h = s.LengthM / m, gamma = s.Gamma;
            bool kerr = gamma != 0;
            var seg = new Segments(s, m);
            var f = Planes<Complex>(m + 1, n); var q = Planes<Complex>(m + 1, n);
            var rho = Planes<Complex>(m + 1, n); var eta = Planes<Complex>(m + 1, n);
            var iF = kerr ? Planes<double>(m + 1, n) : null; var iB = kerr ? Planes<double>(m + 1, n) : null;
            var work = new Complex[n]; var wave = new Complex[n]; var inc = new Complex[n];
            var round = Complex.FromPolarCoordinates(1, 2 * ((s.K0 * s.LengthM) % (2 * Math.PI)));
            var counterFace = new Complex[n];                                        // t_b C e^{-i W L / v}
            if (s.Counter != null)
                for (int i = 0; i < n; i++) counterFace[i] = s.Tb[i] * s.Counter[i] * Complex.FromPolarCoordinates(1, -s.FrameK[i] * s.LengthM);
            double Weight(int k) => k == 0 || k == m ? 0.5 * h : h;

            var r = new SpectralResult { LastChange = double.PositiveInfinity };
            int rising = 0;
            for (int iteration = 1; iteration <= MaxIterations; iteration++)
            {
                s.Cancel.ThrowIfCancellationRequested();
                s.Progress?.Invoke(Math.Min(0.95, iteration / 40.0));
                // backward sweep: B = rho F + eta just after the kick at each plane
                for (int i = 0; i < n; i++) { rho[m][i] = s.Rb[i] * round; wave[i] = rho[m][i] * f[m][i] + counterFace[i]; }
                if (kerr) Kick(wave, work, iB[m], iF[m], gamma * Weight(m), inc);
                for (int i = 0; i < n; i++) eta[m][i] = counterFace[i] + inc[i];
                for (int k = m - 1; k >= 0; k--)
                {
                    seg.Get(k, out var t, out var rl, out var rr, out var tp, out var sl, out var sr);
                    var next = rho[k + 1]; var e1 = eta[k + 1];
                    if (kerr)
                    {
                        for (int i = 0; i < n; i++) wave[i] = rl[i] * sl * f[k][i] + tp[i] * (next[i] * f[k + 1][i] + e1[i]);
                        Kick(wave, work, iB[k], iF[k], gamma * Weight(k), inc);
                    }
                    for (int i = 0; i < n; i++)
                    {
                        var den = 1 / (1 - next[i] * rr[i] * sr);
                        rho[k][i] = rl[i] * sl + tp[i] * next[i] * t[i] * den;
                        eta[k][i] = tp[i] * (next[i] * q[k + 1][i] + e1[i]) * den + inc[i];
                    }
                }

                // forward sweep
                double change = 0, size = 0;
                for (int i = 0; i < n; i++) wave[i] = s.Tf[i] * s.Input[i] + s.Rf[i] * (rho[0][i] * f[0][i] + eta[0][i]);
                if (kerr) Kick(wave, work, iF[0], iB[0], gamma * Weight(0), inc);
                for (int i = 0; i < n; i++)
                {
                    var next = (s.Tf[i] * s.Input[i] + s.Rf[i] * eta[0][i] + inc[i]) / (1 - s.Rf[i] * rho[0][i]);
                    change = MaxKeepingNaN(change, Sq(next - f[0][i])); size = MaxKeepingNaN(size, Sq(next));
                    f[0][i] = next; q[0][i] = inc[i];
                }
                for (int k = 0; k < m; k++)
                {
                    seg.Get(k, out var t, out var rl, out var rr, out var tp, out var sl, out var sr);
                    for (int i = 0; i < n; i++)
                    {
                        var through = t[i] * f[k][i];
                        var back = (rho[k + 1][i] * (through + q[k + 1][i]) + eta[k + 1][i]) / (1 - rho[k + 1][i] * rr[i] * sr);
                        wave[i] = through + rr[i] * sr * back;
                    }
                    if (kerr) Kick(wave, work, iF[k + 1], iB[k + 1], gamma * Weight(k + 1), inc);
                    for (int i = 0; i < n; i++)
                    {
                        var next = wave[i] + inc[i];
                        change = MaxKeepingNaN(change, Sq(next - f[k + 1][i])); size = MaxKeepingNaN(size, Sq(next));
                        f[k + 1][i] = next; q[k + 1][i] = inc[i];
                    }
                }
                // a field that has blown up to NaN is not converged: only a field that is zero everywhere changes by exactly 0
                double relative = size > 0 ? Math.Sqrt(change / size) : size == 0 && change == 0 ? 0 : double.NaN;
                r.Iterations = iteration;
                rising = iteration > 10 && !(relative <= r.LastChange) ? rising + 1 : 0;
                r.LastChange = relative;
                if (!kerr || relative < Tolerance) { r.Converged = true; break; }
                if (rising >= 5 || double.IsNaN(relative) || double.IsInfinity(size)) break;
            }

            var transmitted = new Complex[n]; var reflected = new Complex[n];
            for (int i = 0; i < n; i++)
            {
                transmitted[i] = s.Tb[i] * f[m][i];
                if (s.Counter != null) transmitted[i] -= s.Rb[i] * Complex.Conjugate(round) * s.Counter[i] * Complex.FromPolarCoordinates(1, -s.FrameK[i] * s.LengthM);
                reflected[i] = s.Tf[i] * (rho[0][i] * f[0][i] + eta[0][i]) - s.Rf[i] * s.Input[i];
            }
            r.Transmitted = transmitted; r.Reflected = reflected;
            if (kerr)
            {
                var phase = new double[n];
                for (int k = 0; k <= m; k++)
                    for (int i = 0; i < n; i++)
                    {
                        phase[i] += gamma * Weight(k) * (iF[k][i] + 2 * iB[k][i]);
                        if (iF[k][i] > r.PeakPowerW) r.PeakPowerW = iF[k][i];
                    }
                for (int i = 0; i < n; i++) r.BIntegralRad = Math.Max(r.BIntegralRad, phase[i]);
            }
            return r;
        }
    }
}
