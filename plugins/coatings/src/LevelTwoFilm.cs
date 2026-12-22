// LevelTwoFilm.cs -- the film laws of Level 2 (quasi-static nonlinear transfer matrix): Kerr, n4, delayed Raman and K-photon absorption of every sublayer.
//
// Scalar form (one polarisation, the field along one direction): dn = n2 [(1 - fR) I_loc + fR (h * I_loc)] + n4 I_loc^2.
// Tensor form (local vector field V, |V|^2 = eta the local intensity over the incident intensity I; isotropic film, Kleinman symmetry):
//   n2:     d eps_ij = 2 n n2 I [(2/3) |V|^2 d_ij + (1/3) V_i* V_j]                                   (Maker and Terhune, Phys. Rev. 137, A801 (1965))
//   n4:     d eps_ij = (2 n n4 I^2 / 10) [(4 |V|^4 + 2 |V.V|^2) d_ij + 4 |V|^2 V_i* V_j]
//   Raman:  d eps = (1 - fR) Kerr + 2 n n2 fR [h_a * (I |V|^2) d_ij + h_b * (I Re(V_i V_j*))], h = h_a + h_b (the core vector Raman term)
// K-photon absorption: Im n = beta I_loc^(K-1) / (2 k_c), so the absorbed power per volume is beta I_loc^K.
// The delayed convolutions are causal sums over the envelope samples with the weights of a piecewise-linear intensity, normalised to 1.
//
// Main classes
//   LevelTwoFilm  Begin(j) (past part of the convolutions), Scalar(s, iLoc) -> dn, Tensor(s, I, V) -> d eps, MultiphotonIm(s, iLoc, kc), Commit(j, I, eta, V), Reset().
// Docs: docs/plugins/coatings.md#level-2-quasi-static-nonlinear-transfer-matrix.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Models;

namespace UltrafastEngine.Plugins.Coatings
{
    internal sealed class LevelTwoFilm
    {
        private const int SubSteps = 32;
        private readonly double[] _n2, _n4, _fR, _n, _beta;
        private readonly int _order, _ns, _nt;
        private readonly bool _vector;
        private readonly double[][] _wa, _wb;         // per sublayer: kernel weights of h_a (scalar: of h) and h_b; null without Raman
        private readonly double[][][] _hist;          // per sublayer: [0] I |V|^2, [1..6] I Re(V_i V_j*) for (xx, yy, zz, xy, xz, yz)
        private readonly double[][] _past;            // per sublayer: the convolutions over the earlier samples (same order, [0] with h_a)
        private static readonly int[] First = { 0, 1, 2, 0, 0, 1 }, Second = { 0, 1, 2, 1, 2, 2 };

        public LevelTwoFilm(NonlinearProblem pr, IList<int> owner, double[] nLin, double dt, int samples, bool vector)
        {
            _ns = owner.Count; _nt = samples; _vector = vector; _n = nLin;
            _n2 = owner.Select(l => pr.N2[l]).ToArray();
            _n4 = owner.Select(l => pr.N4 != null ? pr.N4[l] : 0).ToArray();
            _fR = owner.Select(l => pr.RamanFraction != null && pr.N2[l] != 0 ? pr.RamanFraction[l] : 0).ToArray();
            _beta = owner.Select(l => pr.Multiphoton != null ? pr.Multiphoton.Beta[l] : 0).ToArray();
            _order = pr.Multiphoton?.Order ?? 2;
            _wa = new double[_ns][]; _wb = new double[_ns][]; _hist = new double[_ns][][]; _past = new double[_ns][];
            var made = new Dictionary<IDelayedResponse, (double[], double[])>();
            for (int s = 0; s < _ns; s++)
            {
                if (_fR[s] == 0) continue;
                var r = pr.Raman[owner[s]];
                if (!made.TryGetValue(r, out var w)) made[r] = w = Weights(r, dt, samples, vector);
                (_wa[s], _wb[s]) = w;
                _hist[s] = Enumerable.Range(0, 7).Select(_ => new double[samples]).ToArray();
                _past[s] = new double[7];
            }
        }

        /// <summary>w_m = int h(tau) hat(tau / dt - m) dtau: the causal convolution of a piecewise-linear intensity, sum normalised to 1. With a vector
        /// response in the tensor form: (h - h_b, h_b) on the same normalisation.</summary>
        private static (double[] a, double[] b) Weights(IDelayedResponse r, double dt, int n, bool vector)
        {
            int m = n * SubSteps; double step = dt / SubSteps;
            var t = new double[m]; for (int i = 0; i < m; i++) t[i] = i * step;
            double[] Project(double[] h)
            {
                var w = new double[n];
                for (int i = 0; i < m; i++)
                {
                    int k = i / SubSteps; double f = (i - k * SubSteps) / (double)SubSteps, v = h[i] * step * (i == 0 ? 0.5 : 1);
                    w[k] += (1 - f) * v; if (k + 1 < n) w[k + 1] += f * v;
                }
                return w;
            }
            var total = Project(r.Evaluate(t));
            double sum = total.Sum();
            if (!(sum > 0)) throw new InvalidOperationException("the Raman response " + r.Description + " has no positive integral on the time grid");
            double[] aniso = null;
            if (vector && r is IVectorDelayedResponse v && v.AnisotropicFraction > 0) aniso = Project(v.EvaluateAnisotropic(t));
            for (int i = 0; i < n; i++) { total[i] /= sum; if (aniso != null) { aniso[i] /= sum; total[i] -= aniso[i]; } }
            return (total, aniso);
        }

        public void Reset() { foreach (var h in _hist) if (h != null) foreach (var x in h) Array.Clear(x, 0, x.Length); }

        /// <summary>The part of every delayed convolution at sample j that the earlier samples give.</summary>
        public void Begin(int j)
        {
            for (int s = 0; s < _ns; s++)
            {
                if (_past[s] == null) continue;
                var p = _past[s]; var h = _hist[s]; var wa = _wa[s]; var wb = _wb[s];
                Array.Clear(p, 0, 7);
                for (int m = 1; m <= j; m++)
                {
                    p[0] += wa[m] * h[0][j - m];
                    if (wb != null) for (int c = 1; c < 7; c++) p[c] += wb[m] * h[c][j - m];
                }
            }
        }

        public double Scalar(int s, double iLoc)
        {
            double fR = _fR[s];
            double kerr = fR == 0 ? iLoc : (1 - fR) * iLoc + fR * (_past[s][0] + _wa[s][0] * iLoc);
            return _n2[s] * kerr + _n4[s] * iLoc * iLoc;
        }

        public Complex[,] Tensor(int s, double I, Complex[] v)
        {
            double n = _n[s], n2 = _n2[s], n4 = _n4[s], fR = _fR[s];
            if (n2 == 0 && n4 == 0) return null;
            double norm = 0; Complex sq = 0;
            for (int i = 0; i < 3; i++) { norm += v[i].Real * v[i].Real + v[i].Imaginary * v[i].Imaginary; sq += v[i] * v[i]; }
            double c2 = 2 * n * n2 * I * (1 - fR), c4 = 2 * n * n4 * I * I / 10;
            double sq2 = sq.Real * sq.Real + sq.Imaginary * sq.Imaginary;
            var d = new Complex[3, 3];
            double diag = c2 * 2.0 / 3 * norm + c4 * (4 * norm * norm + 2 * sq2);
            if (fR != 0) diag += 2 * n * n2 * fR * (_past[s][0] + _wa[s][0] * I * norm);
            for (int i = 0; i < 3; i++)
                for (int k = 0; k < 3; k++)
                    d[i, k] = (c2 / 3 + c4 * 4 * norm) * Complex.Conjugate(v[i]) * v[k] + (i == k ? diag : 0);
            if (fR != 0 && _wb[s] != null)
                for (int c = 0; c < 6; c++)
                {
                    int i = First[c], k = Second[c];
                    double x = 2 * n * n2 * fR * (_past[s][c + 1] + _wb[s][0] * I * (v[i] * Complex.Conjugate(v[k])).Real);
                    d[i, k] += x; if (i != k) d[k, i] += x;
                }
            return d;
        }

        public double MultiphotonIm(int s, double iLoc, double kc) => _beta[s] == 0 ? 0 : _beta[s] * Math.Pow(Math.Max(0, iLoc), _order - 1) / (2 * kc);

        /// <summary>Records the settled intensity (and local field) of sample j.</summary>
        public void Commit(int j, double I, double[] eta, Complex[][] v)
        {
            for (int s = 0; s < _ns; s++)
            {
                if (_hist[s] == null) continue;
                _hist[s][0][j] = eta[s] * I;
                if (!_vector) continue;
                for (int c = 0; c < 6; c++) _hist[s][c + 1][j] = I * (v[s][First[c]] * Complex.Conjugate(v[s][Second[c]])).Real;
            }
        }
    }
}
