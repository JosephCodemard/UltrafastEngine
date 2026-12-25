// Berreman4x4.cs -- 4x4 transfer matrix of a stack of homogeneous anisotropic sublayers between isotropic media (Berreman, J. Opt. Soc. Am. 62,
// 502 (1972)): the reference solver for coatings in which s and p couple inside the stack (the Kerr coherent term with two polarisations).
//
// Coordinates: z into the stack (incident side first), x in the plane of incidence, y normal to it; fields e^{i(k0 xi x - omega t)}, a positive
// imaginary index absorbs, xi = n0 sin(theta0). With H~ = Z0 H and Psi = (Ex, H~y, Ey, -H~x), dPsi/dz = i k0 Delta Psi (non-magnetic medium,
// Ez = -(xi H~y + e_zx Ex + e_zy Ey) / e_zz eliminated). A sublayer is the matrix exponential (scaling and squaring, degree-8 Taylor).
//
// Amplitudes are those of unit-vector fields (s: E_y; p: the field vector of the transported basis, tangential part cos(theta) of it), with the
// engine sign r_p = r_s at normal incidence; t is power-normalised (|t|^2 = transmittance), as ThinFilm.Evaluate.
//
// Main classes
//   JonesRT      Rss, Rsp, Rps, Rpp, Tss, Tsp, Tps, Tpp (first letter: output, second: input).
//   Berreman4x4  static Solve(n0, ns, xi, k0, eps[][3,3], d[], fieldOut = null, substrateDiagonal = null) -> JonesRT.
// Docs: docs/plugins/coatings.md#anisotropic-reference-solver-berreman-4x4.
using System;
using System.Numerics;
using UltrafastEngine.Physics;

namespace UltrafastEngine.Plugins.Coatings
{
    /// <summary>Jones reflection and transmission of a stack: <c>Rsp</c> is the s output for a p input.</summary>
    public sealed class JonesRT
    {
        public Complex Rss, Rsp, Rps, Rpp, Tss, Tsp, Tps, Tpp;
    }

    /// <summary>Berreman 4x4 solution of a stack of anisotropic sublayers between isotropic media.</summary>
    public static class Berreman4x4
    {
        private static readonly Complex I = Complex.ImaginaryOne;

        /// <summary>Reflection and transmission of the stack.</summary>
        /// <param name="n0">Index of the incident medium (lossless).</param>
        /// <param name="ns">Index of the substrate.</param>
        /// <param name="xi">n0 sin(theta0).</param>
        /// <param name="k0">omega / c (1/m).</param>
        /// <param name="eps">Relative permittivity tensor of each sublayer, incident side first.</param>
        /// <param name="d">Thickness of each sublayer (m).</param>
        /// <param name="fieldOut">When given (one entry per sublayer), the electric field at the sublayer centre: { Ex, Ey, Ez } for a unit s input,
        /// then { Ex, Ey, Ez } for a unit p input.</param>
        /// <param name="substrateDiagonal">A uniaxial or biaxial substrate with a diagonal tensor (xx, yy, zz) in place of <paramref name="ns"/>.</param>
        public static JonesRT Solve(Complex n0, Complex ns, double xi, double k0, Complex[][,] eps, double[] d, Complex[][] fieldOut = null,
            (Complex xx, Complex yy, Complex zz)? substrateDiagonal = null)
        {
            if (eps == null || d == null || eps.Length != d.Length) throw new ArgumentException("eps and d must have one entry per sublayer");
            int n = d.Length;
            var c0 = ThinFilm.CosTheta(n0, xi);
            Complex eta0s = n0 * c0, eta0p = n0 / c0, etaSs, etaSp;
            if (substrateDiagonal is (Complex xx, Complex yy, Complex zz))
            {
                etaSs = Forward(Complex.Sqrt(yy - xi * xi));
                var q = Forward(Complex.Sqrt(xx * (1 - xi * xi / zz)));
                etaSp = xx / q;
            }
            else
            {
                var cs = ThinFilm.CosTheta(ns, xi);
                etaSs = ns * cs; etaSp = ns / cs;
            }
            // columns: transmitted p (unit tangential Ex) and transmitted s (unit Ey), carried up to the incident side
            var v = new Complex[4, 2];
            v[0, 0] = 1; v[1, 0] = etaSp;
            v[2, 1] = 1; v[3, 1] = etaSs;
            var mids = fieldOut != null ? new Complex[n][,] : null;
            for (int j = n - 1; j >= 0; j--)
            {
                var half = Exponential(Delta(eps[j], xi), -I * k0 * d[j] / 2);
                var mid = Times(half, v);
                if (mids != null) mids[j] = mid;
                v = Times(half, mid);
            }
            // incident and reflected tangential amplitudes: a = A t, b = B t, t = (p, s)
            var A = new Complex[2, 2]; var B = new Complex[2, 2];
            for (int c = 0; c < 2; c++)
            {
                A[0, c] = (v[0, c] + v[1, c] / eta0p) / 2; B[0, c] = (v[0, c] - v[1, c] / eta0p) / 2;
                A[1, c] = (v[2, c] + v[3, c] / eta0s) / 2; B[1, c] = (v[2, c] - v[3, c] / eta0s) / 2;
            }
            var det = A[0, 0] * A[1, 1] - A[0, 1] * A[1, 0];
            var t = new[,] { { A[1, 1] / det, -A[0, 1] / det }, { -A[1, 0] / det, A[0, 0] / det } };   // A^-1: substrate (p, s) per incident (p, s)
            var r = new Complex[2, 2];
            for (int a = 0; a < 2; a++) for (int b = 0; b < 2; b++) r[a, b] = B[a, 0] * t[0, b] + B[a, 1] * t[1, b];
            // tangential amplitudes to unit-vector amplitudes (p: tangential = cos(theta0) x unit)
            double cos0 = c0.Real;
            var scaleIn = new[] { cos0, 1.0 };
            var res = new JonesRT
            {
                Rpp = r[0, 0], Rps = r[0, 1] / cos0, Rsp = r[1, 0] * cos0, Rss = r[1, 1]
            };
            // power-normalised transmission: |T|^2 = Re(eta_out,substrate) |t_tangential|^2 / Re(eta_in,0), per unit-vector input
            Complex Power(int a, int b)
            {
                double etaOut = Math.Max(0, (a == 0 ? etaSp : etaSs).Real), etaIn = (b == 0 ? eta0p : eta0s).Real;
                return t[a, b] * Math.Sqrt(etaOut / etaIn);
            }
            res.Tpp = Power(0, 0); res.Tps = Power(0, 1); res.Tsp = Power(1, 0); res.Tss = Power(1, 1);
            if (fieldOut != null)
                for (int j = 0; j < n; j++)
                {
                    var e = new Complex[6];
                    for (int input = 0; input < 2; input++)          // 0: s, 1: p
                    {
                        int col = input == 0 ? 1 : 0;
                        Complex tp = t[0, col] * scaleIn[col], ts = t[1, col] * scaleIn[col];
                        Complex ex = mids[j][0, 0] * tp + mids[j][0, 1] * ts, hy = mids[j][1, 0] * tp + mids[j][1, 1] * ts,
                                ey = mids[j][2, 0] * tp + mids[j][2, 1] * ts;
                        var ep = eps[j];
                        e[3 * input] = ex; e[3 * input + 1] = ey; e[3 * input + 2] = -(xi * hy + ep[2, 0] * ex + ep[2, 1] * ey) / ep[2, 2];
                    }
                    fieldOut[j] = e;
                }
            return res;
        }

        /// <summary>The root that decays (or propagates) towards +z.</summary>
        private static Complex Forward(Complex q) => q.Imaginary < 0 || (q.Imaginary == 0 && q.Real < 0) ? -q : q;

        private static Complex[,] Delta(Complex[,] e, double xi)
        {
            Complex zz = e[2, 2];
            var m = new Complex[4, 4];
            m[0, 0] = -xi * e[2, 0] / zz; m[0, 1] = 1 - xi * xi / zz; m[0, 2] = -xi * e[2, 1] / zz;
            m[1, 0] = e[0, 0] - e[0, 2] * e[2, 0] / zz; m[1, 1] = -xi * e[0, 2] / zz; m[1, 2] = e[0, 1] - e[0, 2] * e[2, 1] / zz;
            m[2, 3] = 1;
            m[3, 0] = e[1, 0] - e[1, 2] * e[2, 0] / zz; m[3, 1] = -xi * e[1, 2] / zz; m[3, 2] = e[1, 1] - xi * xi - e[1, 2] * e[2, 1] / zz;
            return m;
        }

        /// <summary>exp(f m) of a 4x4 matrix: scale to a row-sum norm of 1/16, Taylor series of degree 8 (truncation below 1e-16), square back.</summary>
        private static Complex[,] Exponential(Complex[,] m, Complex f)
        {
            double norm = 0;
            for (int i = 0; i < 4; i++)
            {
                double row = 0;
                for (int j = 0; j < 4; j++) row += Complex.Abs(f * m[i, j]);
                norm = Math.Max(norm, row);
            }
            int s = 0;
            while (norm > 1.0 / 16 && s < 60) { norm /= 2; s++; }
            var scale = f / Math.Pow(2, s);
            var x = new Complex[4, 4];
            for (int i = 0; i < 4; i++) for (int j = 0; j < 4; j++) x[i, j] = scale * m[i, j];
            // Horner: I + x (I + x/2 (I + x/3 (...)))
            var sum = Identity();
            for (int k = 8; k >= 1; k--)
            {
                var p = Times(x, sum);
                sum = Identity();
                for (int i = 0; i < 4; i++) for (int j = 0; j < 4; j++) sum[i, j] += p[i, j] / k;
            }
            for (int k = 0; k < s; k++) sum = Times(sum, sum);
            return sum;
        }

        private static Complex[,] Identity()
        {
            var m = new Complex[4, 4];
            for (int i = 0; i < 4; i++) m[i, i] = 1;
            return m;
        }

        private static Complex[,] Times(Complex[,] a, Complex[,] b)
        {
            int cols = b.GetLength(1);
            var c = new Complex[4, cols];
            for (int i = 0; i < 4; i++)
                for (int k = 0; k < 4; k++)
                {
                    var aik = a[i, k];
                    if (aik == Complex.Zero) continue;
                    for (int j = 0; j < cols; j++) c[i, j] += aik * b[k, j];
                }
            return c;
        }
    }
}
