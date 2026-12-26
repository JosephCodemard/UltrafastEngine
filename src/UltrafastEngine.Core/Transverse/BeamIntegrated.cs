// BeamIntegrated.cs -- time-domain readings integrated over the beam.
//
// The field a pulse with a carried profile holds is E(r, t) = IFFT_w[A(w) P(r, w)], sum_m w_m |P_m(w)|^2 = 1. A detector that takes the
// whole beam reads P(t) = sum_m w_m |E_m(t)|^2; a nonlinear diagnostic with equal arms sums its local signal over the points. The collapsed
// 1-D field A has the area-weighted phase of the beam and is not that signal when space and time are coupled.
//
// A real measurement collimates and steers the beam first, which removes a delay quadratic (curvature) and linear (tilt) in position. So the
// curvature (and, cartesian, the mean phase gradient) of the profile at its main stored frequency w_main is fitted and
// exp(-i (w / w_main) phi(r)) applied to P, w clamped to the stored range. Chromatic curvature and space-time coupling stay.
//
//   sealed class BeamIntegrated
//     static BeamIntegrated For(PulseField p, out string note)          null = read the collapsed field (no profile, separable profile,
//                                                                       continuous wave, or light at frequencies the profile does not
//                                                                       cover: then a note)
//     (Complex[][] X, Complex[][] Y) Modes(PulseField p)                few spectra with sum_k |c_k(t)|^2 = sum_m w_m |E_m(t)|^2
//     BeamPoints Points(PulseField p, int maxPoints)                    the points of the beam, for nonlinear diagnostics
//   sealed class BeamPoints
//     int Count; string Note; void Spectrum(int k, int order, Complex[] x, Complex[] y)
//
// Caller: Results/PulseMetrics.BeamPower. Reference: docs/reference/transverse.md (collapse to 1-D). Tests: BeamIntegratedTests.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using UltrafastEngine.Numerics;
using UltrafastEngine.Pulses;

namespace UltrafastEngine.Transverse
{
    /// <summary>The beam of a pulse with a carried transverse profile, collimated and steered, for readings integrated over it.</summary>
    public sealed class BeamIntegrated
    {
        /// <summary>A profile whose stored samples all equal the main one to this (rms over the beam) is separable.</summary>
        private const double SeparableTolerance = 1e-9;
        /// <summary>Energy share outside the strongest frequency bin below which the field is a continuous wave.</summary>
        private const double OneBinTolerance = 1e-12;
        /// <summary>Share of the pulse energy outside the profile's frequencies above which the profile says nothing about the pulse.</summary>
        private const double OutsideLimit = 0.05;
        /// <summary>Energy share of the weakest points left out of <see cref="Points"/>.</summary>
        private const double DroppedEnergy = 1e-6;
        /// <summary>Energy share a mode basis may leave out.</summary>
        private const double ModeResidual = 1e-8;

        private readonly TransverseProfile _prof;
        private readonly ITransverseBasis _basis;
        private readonly double[] _omega;                // stored frequencies of the profile
        private readonly double[] _phi;                  // collimation and steering phase per point, at the main stored frequency
        private readonly double _mainOmega;
        private readonly int _sub;                       // nodes per stored interval (the profile is smooth inside one)
        private readonly double[] _om;                   // node frequencies
        private readonly Complex[] _mainX, _mainY;       // corrected profile at the main stored frequency
        private readonly int _nodes;
        private Complex[] _qx, _qy;                      // corrected profile at the nodes [m * J + j]: built for Points only

        private BeamIntegrated(TransverseProfile prof, double[] phi, double mainOmega, int mainSample)
        {
            _prof = prof; _basis = prof.Basis; _omega = prof.Omega; _phi = phi; _mainOmega = mainOmega;
            int M = _basis.M, nf = _omega.Length;
            // three nodes an interval carry the cubic; more where it is cheap (the Gram matrix grows with the nodes squared)
            _sub = M > 4096 ? 3 : Math.Max(3, Math.Min(8, 384 / (nf - 1)));
            _nodes = (nf - 1) * _sub + 1;
            _om = new double[_nodes];
            for (int j = 0; j < _nodes; j++)
            {
                int f = Math.Min(nf - 2, j / _sub);
                _om[j] = j == _nodes - 1 ? _omega[nf - 1] : _omega[f] + (_omega[f + 1] - _omega[f]) * (j - f * _sub) / _sub;
            }
            _mainX = Main(prof.Data); _mainY = prof.DataY == null ? _mainX : Main(prof.DataY);
            Complex[] Main(Complex[] data)
            {
                var r = new Complex[M];
                for (int m = 0; m < M; m++) r[m] = data[m * nf + mainSample] * Complex.FromPolarCoordinates(1, -phi[m]);
                return r;
            }
        }

        // a node without a shape (no light there when the profile was made) takes its nearest neighbour's
        private int[] SourceNodes(Complex[] data)
        {
            int M = _basis.M, J = _nodes, nf = _omega.Length;
            var dark = new bool[nf];
            for (int f = 0; f < nf; f++)
            {
                dark[f] = true;
                for (int m = 0; m < M && dark[f]; m++) if (data[m * nf + f] != Complex.Zero) dark[f] = false;
            }
            var empty = new bool[J];
            for (int j = 0; j < J; j++)
            {
                int f = Math.Min(nf - 2, j / _sub), k = j - f * _sub;
                empty[j] = k == 0 ? dark[f] : k == _sub ? dark[f + 1] : dark[f] && dark[f + 1];
            }
            var source = new int[J];
            for (int j = 0; j < J; j++)
            {
                source[j] = j;
                for (int d = 1; empty[j] && d < J; d++)
                {
                    int k = j - d >= 0 && !empty[j - d] ? j - d : j + d < J && !empty[j + d] ? j + d : -1;
                    if (k >= 0) { source[j] = k; break; }
                }
            }
            return source;
        }

        // the profile of point m at a node, collimated and steered
        private Complex Value(Complex[] data, int m, int node)
        {
            int nf = _omega.Length, f = Math.Min(nf - 2, node / _sub), k = node - f * _sub;
            var v = k == 0 ? data[m * nf + f] : k == _sub ? data[m * nf + f + 1] : TransverseProfile.Interpolate(data[m * nf + f], data[m * nf + f + 1], (double)k / _sub);
            return v * Complex.FromPolarCoordinates(1, -_om[node] / _mainOmega * _phi[m]);
        }

        // the corrected profile at every node, unit norm at each
        private Complex[] AtNodes(Complex[] data)
        {
            int M = _basis.M, J = _nodes;
            var q = new Complex[M * J]; var source = SourceNodes(data);
            Each(M, (long)M * J, m => { for (int j = 0; j < J; j++) q[m * J + j] = Value(data, m, source[j]); });
            for (int j = 0; j < J; j++)
            {
                double norm = 0;
                for (int m = 0; m < M; m++) { var v = q[m * J + j]; norm += _basis.Weights[m] * (v.Real * v.Real + v.Imaginary * v.Imaginary); }
                if (!(norm > 0)) continue;
                double sc = 1 / Math.Sqrt(norm);
                for (int m = 0; m < M; m++) q[m * J + j] *= sc;
            }
            return q;
        }

        // G[a, b] = sum_m w_m conj(q_a(m)) q_b(m) over the given nodes, accumulated over blocks of points so that the profile
        // at all nodes is never held at once (a large cartesian grid)
        private Complex[] Gram(Complex[] data, int[] nodes)
        {
            const int Block = 512;
            int M = _basis.M, K = nodes.Length, blocks = (M + Block - 1) / Block;
            var source = SourceNodes(data);
            var part = new double[blocks][];
            Each(blocks, (long)M * K * K, b =>
            {
                int first = b * Block, len = Math.Min(Block, M - first);
                var re = new double[K * len]; var im = new double[K * len];
                for (int i = 0; i < len; i++)
                {
                    double sw = Math.Sqrt(_basis.Weights[first + i]);
                    for (int a = 0; a < K; a++)
                    {
                        var v = Value(data, first + i, source[nodes[a]]);
                        re[a * len + i] = sw * v.Real; im[a * len + i] = sw * v.Imaginary;
                    }
                }
                var g = part[b] = new double[2 * K * K];
                for (int a = 0; a < K; a++)
                    for (int c = a; c < K; c++)
                    {
                        double sr = 0, si = 0;
                        for (int i = 0, x = a * len, y = c * len; i < len; i++, x++, y++)
                        {
                            sr += re[x] * re[y] + im[x] * im[y];
                            si += re[x] * im[y] - im[x] * re[y];
                        }
                        g[2 * (a * K + c)] = sr; g[2 * (a * K + c) + 1] = si;
                    }
            });
            var sum = new Complex[K * K];
            for (int b = 0; b < blocks; b++)        // in block order: the same result on any number of threads
                for (int a = 0; a < K; a++)
                    for (int c = a; c < K; c++) sum[a * K + c] += new Complex(part[b][2 * (a * K + c)], part[b][2 * (a * K + c) + 1]);
            for (int a = 0; a < K; a++)
                for (int c = 0; c < a; c++) sum[a * K + c] = Complex.Conjugate(sum[c * K + a]);
            return sum;
        }

        /// <summary>The beam of <paramref name="p"/> for a reading integrated over it, or null when the collapsed field is that reading
        /// (no profile, or a separable one) or nothing better is known (<paramref name="note"/> then says why).</summary>
        public static BeamIntegrated For(PulseField p, out string note)
        {
            note = null;
            var prof = p?.Profile;
            if (prof == null || prof.Omega.Length < 2) return null;
            if (prof.Stale != null)
            {
                note = "reads the beam's collapsed field, not integrated over the beam: the transverse profile was made before " + prof.Stale;
                return null;
            }
            var B = prof.Basis; int M = B.M, nf = prof.Omega.Length;
            var om = p.Grid.OmegaAbsolute;
            double lo = 2 * prof.Omega[0] - prof.Omega[1], hi = 2 * prof.Omega[nf - 1] - prof.Omega[nf - 2], total = 0, outside = 0, ey = 0, strongest = 0;
            for (int i = 0; i < om.Length; i++)
            {
                double y = p.Ay[i].Real * p.Ay[i].Real + p.Ay[i].Imaginary * p.Ay[i].Imaginary;
                double e = p.Ax[i].Real * p.Ax[i].Real + p.Ax[i].Imaginary * p.Ax[i].Imaginary + y;
                total += e; ey += y; strongest = Math.Max(strongest, e);
                if (om[i] < lo || om[i] > hi) outside += e;
            }
            if (!(total > 0)) return null;
            // a continuous wave: with all the light in one frequency bin the beam's power is the collapsed one (sum w |P|^2 = 1)
            if (total - strongest <= OneBinTolerance * total) return null;
            if (outside > OutsideLimit * total)
            {
                note = string.Format(CultureInfo.InvariantCulture, "reads the beam's collapsed field, not integrated over the beam: {0:P0} of the pulse energy lies outside the frequencies of the transverse profile (another carrier, for example a harmonic)", outside / total);
                return null;
            }

            // collimate and steer: the achromatic curvature and tilt of the main stored frequency, on the stronger polarisation
            int main = prof.MainSample;
            var data = prof.DataY != null && ey > 0.5 * total ? prof.DataY : prof.Data;
            var view = ReferenceEquals(data, prof.Data) ? prof : new TransverseProfile(B, prof.Omega, data, prof.Origin) { SampleWeights = prof.SampleWeights };
            double a = TransverseOps.Curvature(view)[main], gx = 0, gy = 0, x0 = 0, y0 = 0;
            var phi = new double[M];
            if (B is CartesianBasis cb)
            {
                double s = 0;
                for (int m = 0; m < M; m++)
                {
                    var v = data[m * nf + main]; double q = B.Weights[m] * (v.Real * v.Real + v.Imaginary * v.Imaginary);
                    s += q; x0 += q * B.X[m]; y0 += q * B.Y[m];
                }
                if (s > 0) { x0 /= s; y0 /= s; }
                gx = MeanGradient(data, cb, nf, main, 0) is var mx && mx.Ok ? mx.Gradient - 2 * a * (mx.Position - x0) : 0;
                gy = MeanGradient(data, cb, nf, main, 1) is var my && my.Ok ? my.Gradient - 2 * a * (my.Position - y0) : 0;
                for (int m = 0; m < M; m++) { double dx = B.X[m] - x0, dy = B.Y[m] - y0; phi[m] = a * (dx * dx + dy * dy) + gx * dx + gy * dy; }
            }
            else for (int m = 0; m < M; m++) phi[m] = a * B.Radius[m] * B.Radius[m];
            double wMain = prof.Omega[main];

            if (Separable(prof, prof.Data, phi, wMain, main) && (prof.DataY == null || Separable(prof, prof.DataY, phi, wMain, main))) return null;
            return new BeamIntegrated(prof, phi, wMain, main);
        }

        // the weighted mean phase step per metre along one axis, and where it was taken
        private static (bool Ok, double Gradient, double Position) MeanGradient(Complex[] data, CartesianBasis cb, int nf, int f, int axis)
        {
            int nx = cb.Nx, ny = cb.Ny, outer = axis == 0 ? ny : nx, inner = axis == 0 ? nx : ny;
            if (inner < 2) return (false, 0, 0);
            double d = axis == 0 ? cb.Dx : cb.Dy, sw = 0, sg = 0, sx = 0;
            for (int o = 0; o < outer; o++)
                for (int i = 0; i + 1 < inner; i++)
                {
                    int m0 = axis == 0 ? i * ny + o : o * ny + i, m1 = axis == 0 ? (i + 1) * ny + o : o * ny + i + 1;
                    var c = Complex.Conjugate(data[m0 * nf + f]) * data[m1 * nf + f];
                    double w = c.Magnitude; if (w <= 0) continue;
                    var at = axis == 0 ? cb.X : cb.Y;
                    sw += w; sg += w * c.Phase / d; sx += w * 0.5 * (at[m0] + at[m1]);
                }
            return sw > 0 ? (true, sg / sw, sx / sw) : (false, 0, 0);
        }

        private static bool Separable(TransverseProfile prof, Complex[] data, double[] phi, double wMain, int main)
        {
            int M = prof.Basis.M, nf = prof.Omega.Length;
            var reference = new Complex[M];
            for (int m = 0; m < M; m++) reference[m] = data[m * nf + main] * Complex.FromPolarCoordinates(1, -phi[m]);
            for (int f = 0; f < nf; f++)
            {
                if (f == main) continue;
                double norm = 0, diff = 0;
                for (int m = 0; m < M; m++)
                {
                    var v = data[m * nf + f] * Complex.FromPolarCoordinates(1, -prof.Omega[f] / wMain * phi[m]);
                    var d = v - reference[m];
                    norm += prof.Basis.Weights[m] * (v.Real * v.Real + v.Imaginary * v.Imaginary);
                    diff += prof.Basis.Weights[m] * (d.Real * d.Real + d.Imaginary * d.Imaginary);
                }
                if (norm > 0 && diff > SeparableTolerance * SeparableTolerance) return false;
            }
            return true;
        }

        /// <summary>For each grid bin: the first of four nodes of one stored interval and the cubic weights (constant outside the range).</summary>
        private (int[] Start, double[] Weight) Stencil(double[] omegaAbs)
        {
            int n = omegaAbs.Length, nf = _omega.Length;
            var start = new int[n]; var w = new double[4 * n];
            for (int i = 0; i < n; i++)
            {
                double om = omegaAbs[i];
                if (om <= _omega[0]) { start[i] = 0; w[4 * i] = 1; continue; }
                if (om >= _omega[nf - 1]) { start[i] = _nodes - 4; w[4 * i + 3] = 1; continue; }
                int lo = 0, hi = nf - 1;
                while (hi - lo > 1) { int mid = (lo + hi) / 2; if (_omega[mid] <= om) lo = mid; else hi = mid; }
                double u = (om - _omega[lo]) / (_omega[hi] - _omega[lo]) * _sub;
                int s = Math.Max(0, Math.Min(_sub - 3, (int)u - 1));
                double t = u - s;
                start[i] = lo * _sub + s;
                w[4 * i] = -(t - 1) * (t - 2) * (t - 3) / 6;
                w[4 * i + 1] = t * (t - 2) * (t - 3) / 2;
                w[4 * i + 2] = -t * (t - 1) * (t - 3) / 2;
                w[4 * i + 3] = t * (t - 1) * (t - 2) / 6;
            }
            return (start, w);
        }

        /// <summary>Spectra c_k with sum_k |c_k(t)|^2 = sum_m w_m |E_m(t)|^2, for x and for y. A spectral phase common to the whole beam
        /// (a compressor, a d-scan) may be applied to the modes.</summary>
        public (Complex[][] X, Complex[][] Y) Modes(PulseField p)
        {
            var om = p.Grid.OmegaAbsolute; var stencil = Stencil(om);
            double total = 0;
            for (int i = 0; i < om.Length; i++)
                total += p.Ax[i].Real * p.Ax[i].Real + p.Ax[i].Imaginary * p.Ax[i].Imaginary + p.Ay[i].Real * p.Ay[i].Real + p.Ay[i].Imaginary * p.Ay[i].Imaginary;
            return (ModesOf(p.Ax, _prof.Data, stencil, total), ModesOf(p.Ay, _prof.DataY ?? _prof.Data, stencil, total));
        }

        private Complex[][] ModesOf(Complex[] a, Complex[] data, (int[] Start, double[] Weight) stencil, double total)
        {
            int M = _basis.M, J = _nodes, n = a.Length;
            // energy of the spectrum at each node
            var energy = new double[J]; bool any = false;
            for (int i = 0; i < n; i++)
            {
                double e = a[i].Real * a[i].Real + a[i].Imaginary * a[i].Imaginary;
                if (e == 0) continue;
                any = true;
                for (int k = 0; k < 4; k++) energy[stencil.Start[i] + k] += e * Math.Abs(stencil.Weight[4 * i + k]);
            }
            if (!any) return new Complex[0][];
            double sum = energy.Sum();
            double share = 0; for (int i = 0; i < n; i++) share += a[i].Real * a[i].Real + a[i].Imaginary * a[i].Imaginary;
            share /= total;

            // pivoted Gram-Schmidt of the node shapes (each of unit norm), weighted by their energy, on their Gram matrix:
            // coefficient[k][c] = <u_k, v_c>, v_c = s_c q_c / |q_c|
            var nodes = Enumerable.Range(0, J).Where(j => energy[j] > 0).ToArray();
            var gram = Gram(data, nodes);
            int K = nodes.Length;
            var len = new double[K]; var s = new double[K]; var left = new double[K];
            for (int c = 0; c < K; c++)
            {
                len[c] = Math.Sqrt(gram[c * K + c].Real);
                s[c] = len[c] > 0 ? Math.Sqrt(share * energy[nodes[c]] / sum) : 0;
                left[c] = s[c] * s[c];
            }
            var coefficient = new List<Complex[]>();
            // a component with next to no energy still keeps one mode
            while (coefficient.Count < Math.Min(M, K) && (coefficient.Count == 0 || left.Sum() >= ModeResidual))
            {
                int best = 0; for (int c = 1; c < K; c++) if (left[c] > left[best]) best = c;
                if (!(left[best] > 0)) break;
                var u = new Complex[K]; double root = Math.Sqrt(left[best]);
                for (int c = 0; c < K; c++)
                {
                    if (!(len[c] > 0)) continue;
                    var v = gram[best * K + c] * (s[best] * s[c] / (len[best] * len[c]));
                    foreach (var prev in coefficient) v -= Complex.Conjugate(prev[best]) * prev[c];
                    u[c] = v / root;
                    left[c] = Math.Max(0, left[c] - (u[c].Real * u[c].Real + u[c].Imaginary * u[c].Imaginary));
                }
                left[best] = 0;
                coefficient.Add(u);
            }

            // mode coefficients at the nodes (of the unit-norm shape), then per bin
            int r = coefficient.Count;
            if (r == 0) return new[] { (Complex[])a.Clone() };
            var alpha = new Complex[r * J];
            for (int k = 0; k < r; k++)
                for (int c = 0; c < K; c++)
                    if (s[c] > 0) alpha[k * J + nodes[c]] = coefficient[k][c] / s[c];
            var modes = new Complex[r][];
            for (int k = 0; k < r; k++) modes[k] = new Complex[n];
            var at = new Complex[r];
            for (int i = 0; i < n; i++)
            {
                if (a[i] == Complex.Zero) continue;
                int s0 = stencil.Start[i]; double norm = 0;
                for (int k = 0; k < r; k++)
                {
                    int o = k * J + s0;
                    var v = alpha[o] * stencil.Weight[4 * i] + alpha[o + 1] * stencil.Weight[4 * i + 1] + alpha[o + 2] * stencil.Weight[4 * i + 2] + alpha[o + 3] * stencil.Weight[4 * i + 3];
                    at[k] = v; norm += v.Real * v.Real + v.Imaginary * v.Imaginary;
                }
                // every bin carries exactly its energy
                if (norm > 0) { var f = a[i] / Math.Sqrt(norm); for (int k = 0; k < r; k++) modes[k][i] = at[k] * f; }
                else modes[0][i] = a[i];
            }
            return modes;
        }

        // independent iterations (the result does not depend on the order); small jobs stay on one thread
        private static void Each(int count, long work, Action<int> body)
        {
            var po = new ParallelOptions { MaxDegreeOfParallelism = work < 1 << 16 ? 1 : ParallelismSettings.MaxDegreeOfParallelism };
            Parallel.For(0, count, po, body);
        }

        /// <summary>The points of the beam for a nonlinear diagnostic: the weakest (1e-6 of the energy together) are left out, and above
        /// <paramref name="maxPoints"/> every k-th is taken with the weights rescaled. Each frequency keeps its energy.</summary>
        public BeamPoints Points(PulseField p, int maxPoints)
        {
            if (_qx == null) { _qx = AtNodes(_prof.Data); _qy = _prof.DataY == null ? _qx : AtNodes(_prof.DataY); }
            int M = _basis.M, J = _nodes, n = p.Grid.N;
            var om = p.Grid.OmegaAbsolute; var stencil = Stencil(om);
            var ex = new double[J]; var ey = new double[J];
            for (int i = 0; i < n; i++)
            {
                double x = p.Ax[i].Real * p.Ax[i].Real + p.Ax[i].Imaginary * p.Ax[i].Imaginary, y = p.Ay[i].Real * p.Ay[i].Real + p.Ay[i].Imaginary * p.Ay[i].Imaginary;
                for (int k = 0; k < 4; k++) { double w = Math.Abs(stencil.Weight[4 * i + k]); ex[stencil.Start[i] + k] += x * w; ey[stencil.Start[i] + k] += y * w; }
            }
            var energy = new double[M];
            for (int m = 0; m < M; m++)
            {
                double s = 0;
                for (int j = 0; j < J; j++)
                {
                    var a = _qx[m * J + j]; var b = _qy[m * J + j];
                    s += ex[j] * (a.Real * a.Real + a.Imaginary * a.Imaginary) + ey[j] * (b.Real * b.Real + b.Imaginary * b.Imaginary);
                }
                energy[m] = s * _basis.Weights[m];
            }
            double total = energy.Sum(), dropped = 0;
            var keep = Enumerable.Repeat(true, M).ToArray();
            foreach (int m in Enumerable.Range(0, M).OrderBy(m => energy[m]))
            {
                if (dropped + energy[m] > DroppedEnergy * total) break;
                dropped += energy[m]; keep[m] = false;
            }
            var idx = Enumerable.Range(0, M).Where(m => keep[m]).ToList();
            string note = null;
            if (idx.Count > maxPoints)
            {
                var all = idx; int step = 1;
                var cb = _basis as CartesianBasis;
                while (idx.Count > maxPoints)
                {
                    step++; int k = step;
                    idx = cb != null ? all.Where(m => m / cb.Ny % k == cb.Nx / 2 % k && (cb.Ny == 1 || m % cb.Ny % k == cb.Ny / 2 % k)).ToList()
                                     : all.Where(m => m % k == k / 2).ToList();
                }
                note = string.Format(CultureInfo.InvariantCulture, "integrated over every {0}. point of the beam{1} ({2} of {3} points)", step, _basis is CartesianBasis ? " in x and in y" : "", idx.Count, all.Count);
            }
            double kept = idx.Sum(m => energy[m]);
            double rescale = kept > 0 ? (total - dropped) / kept : 1;
            return new BeamPoints(p, stencil, J, _qx, _qy, ey.Sum() > ex.Sum() ? _mainY : _mainX, idx.ToArray(), idx.Select(m => _basis.Weights[m] * rescale).ToArray(), note);
        }
    }

    /// <summary>Points of a beam, each a pulse with a quadrature weight (<see cref="BeamIntegrated.Points"/>).</summary>
    public sealed class BeamPoints
    {
        private readonly PulseField _p;
        private readonly int[] _start, _index; private readonly double[] _stencil, _weight, _scaleX, _scaleY, _signal = new double[3];
        private readonly Complex[] _qx, _qy; private readonly int _nodes;

        /// <summary>Number of points.</summary>
        public int Count => _index.Length;
        /// <summary>Set when not every point was taken.</summary>
        public string Note { get; }

        internal BeamPoints(PulseField p, (int[] Start, double[] Weight) stencil, int nodes, Complex[] qx, Complex[] qy, Complex[] main, int[] index, double[] weight, string note)
        {
            _p = p; _start = stencil.Start; _stencil = stencil.Weight; _nodes = nodes; _qx = qx; _qy = qy;
            _index = index; _weight = weight; Note = note;
            _scaleX = Scale(p.Ax, qx); _scaleY = Scale(p.Ay, qy);
            SeparableSignal(main);
        }

        // per bin: 1 / sqrt(sum w |q|^2) over the points taken
        private double[] Scale(Complex[] a, Complex[] q)
        {
            int n = a.Length; var s = new double[n];
            for (int k = 0; k < _index.Length; k++)
            {
                int o = _index[k] * _nodes;
                for (int i = 0; i < n; i++)
                {
                    if (a[i] == Complex.Zero) continue;
                    var v = At(q, o, i);
                    s[i] += _weight[k] * (v.Real * v.Real + v.Imaginary * v.Imaginary);
                }
            }
            for (int i = 0; i < n; i++) s[i] = s[i] > 0 ? 1 / Math.Sqrt(s[i]) : 0;
            return s;
        }

        // sum_m w |g|^(2 order) of the main shape: the local signal of order 1, 2 or 3 of a beam that does not change with frequency
        private void SeparableSignal(Complex[] main)
        {
            double norm = 0;
            for (int k = 0; k < _index.Length; k++) { var v = main[_index[k]]; norm += _weight[k] * (v.Real * v.Real + v.Imaginary * v.Imaginary); }
            for (int k = 0; k < _index.Length; k++)
            {
                var v = main[_index[k]]; double i2 = norm > 0 ? (v.Real * v.Real + v.Imaginary * v.Imaginary) / norm : 0;
                _signal[0] += _weight[k] * i2; _signal[1] += _weight[k] * i2 * i2; _signal[2] += _weight[k] * i2 * i2 * i2;
            }
        }

        private Complex At(Complex[] q, int offset, int i)
        {
            int o = offset + _start[i];
            return q[o] * _stencil[4 * i] + q[o + 1] * _stencil[4 * i + 1] + q[o + 2] * _stencil[4 * i + 2] + q[o + 3] * _stencil[4 * i + 3];
        }

        /// <summary>
        /// The spectra of point <paramref name="k"/>, scaled for a signal of the given order in the local intensity: with H the scaled field,
        /// the sum over the points of |H|^(2 order) is the sum over the beam of w |E|^(2 order). Order 1 (a linear signal: power, or a gate
        /// with a known reference), 2 (second harmonic, autocorrelation), 3 (polarisation gate, self-diffraction). For orders above 1 the
        /// overall scale is that of the collapsed field when the beam does not change with frequency.
        /// </summary>
        public void Spectrum(int k, int order, Complex[] x, Complex[] y)
        {
            // one factor for x and y, so that their balance at each point is kept
            double factor = order == 1 ? Math.Sqrt(_weight[k]) : Math.Pow(_weight[k] / _signal[order - 1], 0.5 / order);
            Fill(x, _p.Ax, _qx, _scaleX, _index[k] * _nodes, factor);
            if (y != null) Fill(y, _p.Ay, _qy, _scaleY, _index[k] * _nodes, factor);
        }

        private void Fill(Complex[] dest, Complex[] a, Complex[] q, double[] scale, int offset, double factor)
        {
            for (int i = 0; i < a.Length; i++) dest[i] = a[i] == Complex.Zero ? Complex.Zero : a[i] * At(q, offset, i) * (scale[i] * factor);
        }
    }
}
