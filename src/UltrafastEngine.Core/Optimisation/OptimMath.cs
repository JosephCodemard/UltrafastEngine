// OptimMath.cs -- small dense linear algebra and random numbers for the optimisers (moved from the fitting plugin's FitMath, unchanged
// so fits give the same bits). No NuGet; net48 and net10.0.
//
//   OptimMath.Gauss(Random)          standard normal (Box-Muller, one value per call)
//   OptimMath.Solve(A, b)            Gaussian elimination with partial pivoting; null when singular
//   OptimMath.Eigen(H)               symmetric eigen-decomposition (cyclic Jacobi): columns of V are eigenvectors, D the eigenvalues
//   OptimMath.PseudoInverse(H)       pseudo-inverse of a symmetric PSD matrix and the null directions (unidentifiable combinations)
using System;
using System.Collections.Generic;
using System.Linq;

namespace UltrafastEngine.Optimisation
{
    public static class OptimMath
    {
        public static double Gauss(Random r) { double u1 = 1 - r.NextDouble(), u2 = r.NextDouble(); return Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2); }

        public static double[] Solve(double[,] A, double[] b)
        {
            int n = b.Length; var M = (double[,])A.Clone(); var x = (double[])b.Clone();
            for (int c = 0; c < n; c++)
            {
                int piv = c; for (int r = c + 1; r < n; r++) if (Math.Abs(M[r, c]) > Math.Abs(M[piv, c])) piv = r;
                if (Math.Abs(M[piv, c]) < 1e-300) return null;
                if (piv != c) { for (int k = 0; k < n; k++) { var t = M[c, k]; M[c, k] = M[piv, k]; M[piv, k] = t; } var tb = x[c]; x[c] = x[piv]; x[piv] = tb; }
                for (int r = c + 1; r < n; r++) { double f = M[r, c] / M[c, c]; for (int k = c; k < n; k++) M[r, k] -= f * M[c, k]; x[r] -= f * x[c]; }
            }
            for (int r = n - 1; r >= 0; r--) { double s = x[r]; for (int k = r + 1; k < n; k++) s -= M[r, k] * x[k]; x[r] = s / M[r, r]; }
            return x;
        }

        /// <summary>Symmetric eigen-decomposition (Jacobi): columns of V are eigenvectors, D the eigenvalues.</summary>
        public static (double[,] V, double[] D) Eigen(double[,] H)
        {
            int n = H.GetLength(0);
            var A = (double[,])H.Clone(); var V = new double[n, n];
            for (int i = 0; i < n; i++) V[i, i] = 1;
            for (int sweep = 0; sweep < 100; sweep++)
            {
                double off = 0, diag = 0; for (int i = 0; i < n; i++) { diag += A[i, i] * A[i, i]; for (int j = i + 1; j < n; j++) off += A[i, j] * A[i, j]; }
                if (off <= 1e-30 * Math.Max(diag, 1e-300)) break;
                for (int p = 0; p < n; p++)
                    for (int q = p + 1; q < n; q++)
                    {
                        if (Math.Abs(A[p, q]) < 1e-300) continue;
                        double th = (A[q, q] - A[p, p]) / (2 * A[p, q]);
                        double t = th == 0 ? 1 : Math.Sign(th) / (Math.Abs(th) + Math.Sqrt(th * th + 1));
                        double c = 1 / Math.Sqrt(t * t + 1), s = t * c;
                        for (int k = 0; k < n; k++) { double akp = A[k, p], akq = A[k, q]; A[k, p] = c * akp - s * akq; A[k, q] = s * akp + c * akq; }
                        for (int k = 0; k < n; k++) { double apk = A[p, k], aqk = A[q, k]; A[p, k] = c * apk - s * aqk; A[q, k] = s * apk + c * aqk; }
                        for (int k = 0; k < n; k++) { double vkp = V[k, p], vkq = V[k, q]; V[k, p] = c * vkp - s * vkq; V[k, q] = s * vkp + c * vkq; }
                    }
            }
            return (V, Enumerable.Range(0, n).Select(i => A[i, i]).ToArray());
        }

        /// <summary>Pseudo-inverse of a symmetric PSD matrix; also the eigenvectors of negligible eigenvalues
        /// (unidentifiable parameter combinations), whose parameters get infinite variance.</summary>
        public static (double[,] Inverse, List<double[]> Null) PseudoInverse(double[,] H)
        {
            int n = H.GetLength(0);
            var (V, D) = Eigen(H);
            double emax = D.Select(Math.Abs).DefaultIfEmpty(0).Max();
            var inv = new double[n, n]; var nul = new List<double[]>();
            for (int k = 0; k < n; k++)
            {
                double ev = D[k];
                if (ev > 1e-10 * emax && ev > 0) { for (int i = 0; i < n; i++) for (int j = 0; j < n; j++) inv[i, j] += V[i, k] * V[j, k] / ev; }
                else nul.Add(Enumerable.Range(0, n).Select(i => V[i, k]).ToArray());
            }
            foreach (var d in nul) for (int i = 0; i < n; i++) if (Math.Abs(d[i]) > 0.1) inv[i, i] = double.PositiveInfinity;
            return (inv, nul);
        }
    }
}
