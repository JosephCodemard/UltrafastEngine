// AngularCoating.cs -- the angle-resolved part of a surface's coefficients r(omega, k) (or t) on the carried transverse profile.
// The 1-D spectrum already holds the coefficients at the central angle theta0 (InterfaceTerm). Here each stored frequency of the profile is taken to
// the transverse wavevector domain and multiplied by H(omega, k) = J(omega, theta(k)) J(omega, theta0)^-1, J the 2x2 Jones matrix of the surface in
// the beam's (x, y) frame, then taken back. The energy this adds or removes scales the 1-D spectrum; the shape goes to the profile.
// Geometry: a plane-wave component at (k_s, k_t) along the surface's s and p directions has cos(theta) = cos(theta0) k_z/k - sin(theta0) k_t/k
// (theta grows for a component tilted towards p), and its plane of incidence is turned about the beam axis by
// alpha = atan2(-(k_s/k) cos(theta0), (k_t/k) cos(theta0) + (k_z/k) sin(theta0)).
//   AngularCoating.Apply(PulseField p, InterfaceTerm t, bool scalar, out string warning, out string note) : PulseField
//   AngularCoating.ApplyToState(ex, ey, basis, omega, t, scalar, beforeCentral) : double   the same on a full field in k space
//   AngularCoating.Angles  number of angles of the coefficient table of each stored frequency (cubic interpolation between them)
// References: K. Artmann, Ann. Phys. 437, 87 (1948): the lateral shift -(1/k) d(phi)/d(theta) of a reflected beam.
using System;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Pulses;

namespace UltrafastEngine.Transverse
{
    public static class AngularCoating
    {
        private const double C = PhysicalConstants.SpeedOfLightMPerS;

        public const int Angles = 64;

        /// <summary>Modes with less than this fraction of the strongest mode's power do not set the angle range of a table.</summary>
        private const double ModeFloor = 1e-14;

        /// <summary>Apply H(omega, k) of <paramref name="t"/> to the carried profile of <paramref name="p"/>, which already holds the term's
        /// central coefficients. Returns <paramref name="p"/> itself when there is nothing to do (no exact profile, a grating, or coefficients that
        /// do not depend on the angle). <paramref name="scalar"/>: the run's scalar polarisation (s/p averaged coefficients).</summary>
        public static PulseField Apply(PulseField p, InterfaceTerm t, bool scalar, out string warning, out string note, bool beforeCentral = false, bool anyProfile = false)
        {
            warning = null; note = null;
            var prof = p.Profile;
            if (prof == null || (!prof.Exact && !anyProfile) || t.Mode == "diffract") return p;
            var basis = prof.Basis;
            bool radial = basis is RadialBasis;
            int M = basis.M, nf = prof.Omega.Length;
            var theta0 = prof.Omega.Select(w => w > 0 ? t.Aoi(w) : 0.0).ToArray();
            if (radial && theta0.Any(a => Math.Abs(a) > 1e-6))
            {
                warning = t.Description + ": the angle-resolved coating factor is not applied: at oblique incidence a radial grid cannot hold its first-order effects (lateral shift, spatial chirp). Use a cartesian transverse grid (\"model\": \"cartesian\").";
                return p;
            }
            bool average = scalar || radial;

            var xk = (Complex[])prof.Data.Clone();
            var yk = (Complex[])(prof.DataY ?? prof.Data).Clone();
            basis.ToK(xk, nf); basis.ToK(yk, nf);
            var uxx = new Complex[M * nf]; var uyx = new Complex[M * nf]; var uxy = new Complex[M * nf]; var uyy = new Complex[M * nf];
            bool dependsOnAngle = false;
            var power = new double[M]; var hxx = new Complex[M]; var hxy = new Complex[M]; var hyx = new Complex[M]; var hyy = new Complex[M];

            for (int f = 0; f < nf; f++)
            {
                double w = prof.Omega[f];
                if (w <= 0)
                {
                    for (int m = 0; m < M; m++) { int k = m * nf + f; uxx[k] = xk[k]; uyy[k] = yk[k]; }
                    continue;
                }
                for (int m = 0; m < M; m++) power[m] = Power(xk[m * nf + f]) + Power(yk[m * nf + f]);
                if (Matrices(basis, t, w, theta0[f], scalar, power, hxx, hxy, hyx, hyy)) dependsOnAngle = true;
                for (int m = 0; m < M; m++)
                {
                    int k = m * nf + f;
                    // before the central coefficients (beforeCentral) H = J0^-1 J, the transpose of J J0^-1 (J and J0 symmetric)
                    uxx[k] = hxx[m] * xk[k]; uyx[k] = (beforeCentral ? hxy[m] : hyx[m]) * xk[k]; uxy[k] = (beforeCentral ? hyx[m] : hxy[m]) * yk[k]; uyy[k] = hyy[m] * yk[k];
                }
            }
            if (!dependsOnAngle) return p;
            if (radial) note = t.Description + ": angle-resolved coating factor on a radial grid: the s/p average per |k| (the depolarisation term in cos 2 phi is dropped)";
            basis.ToSpace(uxx, nf); basis.ToSpace(uyx, nf); basis.ToSpace(uxy, nf); basis.ToSpace(uyy, nf);

            // Gram entries of the two output components per stored frequency: |Ax'|^2 = |Ax|^2 g11 + |Ay|^2 g22 + 2 Re(Ax* Ay g12)
            var g11 = new double[nf]; var g22 = new double[nf]; var g12 = new Complex[nf];
            var h11 = new double[nf]; var h22 = new double[nf]; var h12 = new Complex[nf];
            for (int m = 0; m < M; m++)
            {
                double wt = basis.Weights[m];
                for (int f = 0; f < nf; f++)
                {
                    int k = m * nf + f;
                    g11[f] += wt * Power(uxx[k]); g22[f] += wt * Power(uxy[k]); g12[f] += wt * Complex.Conjugate(uxx[k]) * uxy[k];
                    h11[f] += wt * Power(uyx[k]); h22[f] += wt * Power(uyy[k]); h12[f] += wt * Complex.Conjugate(uyx[k]) * uyy[k];
                }
            }

            var grid = p.Grid; int n = grid.N;
            var ax = new Complex[n]; var ay = new Complex[n];
            double ex2 = 0, ey2 = 0; bool noY = prof.DataY == null;
            for (int i = 0; i < n; i++)
            {
                Complex x = p.Ax[i], y = p.Ay[i];
                if (y != Complex.Zero) noY = false;
                if (x == Complex.Zero && y == Complex.Zero) continue;
                Bracket(prof.Omega, grid.OmegaAbsolute[i], out int f0, out int f1, out double u);
                Complex cross = Complex.Conjugate(x) * y;
                double px2 = Power(x) * ((1 - u) * g11[f0] + u * g11[f1]) + Power(y) * ((1 - u) * g22[f0] + u * g22[f1]) + 2 * (cross * ((1 - u) * g12[f0] + u * g12[f1])).Real;
                double py2 = Power(x) * ((1 - u) * h11[f0] + u * h11[f1]) + Power(y) * ((1 - u) * h22[f0] + u * h22[f1]) + 2 * (cross * ((1 - u) * h12[f0] + u * h12[f1])).Real;
                ax[i] = Complex.FromPolarCoordinates(Math.Sqrt(Math.Max(0, px2)), (x != Complex.Zero ? x : y).Phase);
                ay[i] = Complex.FromPolarCoordinates(Math.Sqrt(Math.Max(0, py2)), (y != Complex.Zero ? y : x).Phase);
                ex2 += Math.Max(0, px2); ey2 += Math.Max(0, py2);
            }
            // light that was purely x stays one component while the depolarisation is negligible (no switch to the vector model for it)
            if (noY && ey2 < 1e-8 * ex2) { Array.Clear(ay, 0, n); ey2 = 0; }

            var dx = new Complex[M * nf]; var dy = new Complex[M * nf];
            var sw = (double[])prof.SampleWeights?.Clone();
            bool differ = false;
            for (int f = 0; f < nf; f++)
            {
                int bin = Nearest(grid.OmegaAbsolute, prof.Omega[f]);
                Complex x = p.Ax[bin], y = p.Ay[bin];
                bool dark = x == Complex.Zero && y == Complex.Zero;
                double nx = 0, ny = 0;
                for (int m = 0; m < M; m++)
                {
                    int k = m * nf + f;
                    dx[k] = dark ? uxx[k] : x * uxx[k] + y * uxy[k];
                    dy[k] = dark ? uyy[k] : x * uyx[k] + y * uyy[k];
                    nx += basis.Weights[m] * Power(dx[k]); ny += basis.Weights[m] * Power(dy[k]);
                }
                if (sw != null && !dark) sw[f] *= (nx + ny) / (Power(x) + Power(y));
                Complex rx = dark ? 1 : Unit(x != Complex.Zero ? x : y), ry = dark ? 1 : Unit(y != Complex.Zero ? y : x);
                bool hasX = nx > 0, hasY = ny > 0 && ey2 > 0;
                for (int m = 0; m < M; m++)
                {
                    int k = m * nf + f;
                    if (hasX) dx[k] *= Complex.Conjugate(rx) / Math.Sqrt(nx);
                    if (hasY) dy[k] *= Complex.Conjugate(ry) / Math.Sqrt(ny);
                }
                for (int m = 0; m < M; m++)
                {
                    int k = m * nf + f;
                    if (!hasX && hasY) dx[k] = dy[k];
                    if (!hasY) dy[k] = dx[k];
                    if ((dx[k] - dy[k]).Magnitude * Math.Sqrt(basis.Weights[m]) > 1e-12) differ = true;
                }
            }
            // only one component lit: the profile is that component's shape
            var data = ex2 > 0 ? dx : dy;
            var q = p.WithSpectrum(ax, ay);
            q.Profile = new TransverseProfile(basis, (double[])prof.Omega.Clone(), data, prof.Origin) { Exact = prof.Exact, SampleWeights = sw, DataY = differ && ex2 > 0 && ey2 > 0 ? dy : null };
            return q;
        }

        /// <summary>
        /// H(omega, k) of <paramref name="t"/> applied to a full field in the transverse wavevector domain (layout [m * n + i], one column per entry of
        /// <paramref name="omega"/>), exact at every frequency: the entry and exit faces of a spatial bulk element. <paramref name="ey"/> null: only the
        /// x to x element acts, and the return value is the power it would have moved to y over the power of <paramref name="ex"/>.
        /// <paramref name="beforeCentral"/>: the field does not yet hold the central coefficients (an exit face, whose 1-D term follows).
        /// </summary>
        public static double ApplyToState(Complex[] ex, Complex[] ey, ITransverseBasis basis, double[] omega, InterfaceTerm t, bool scalar, bool beforeCentral)
        {
            int M = basis.M, n = omega.Length;
            double total = 0, cross = 0;
            var sync = new object();
            System.Threading.Tasks.Parallel.For(0, n, f =>
            {
                double w = omega[f];
                if (w <= 0) return;
                var power = new double[M]; var hxx = new Complex[M]; var hxy = new Complex[M]; var hyx = new Complex[M]; var hyy = new Complex[M];
                for (int m = 0; m < M; m++) power[m] = Power(ex[m * n + f]) + (ey != null ? Power(ey[m * n + f]) : 0);
                Matrices(basis, t, w, t.Aoi(w), scalar, power, hxx, hxy, hyx, hyy);
                double sum = 0, leak = 0;
                for (int m = 0; m < M; m++)
                {
                    int k = m * n + f;
                    Complex x = ex[k], y = ey != null ? ey[k] : Complex.Zero;
                    Complex toY = beforeCentral ? hxy[m] : hyx[m], toX = beforeCentral ? hyx[m] : hxy[m];
                    sum += power[m]; leak += Power(toY * x);
                    ex[k] = hxx[m] * x + toX * y;
                    if (ey != null) ey[k] = toY * x + hyy[m] * y;
                }
                lock (sync) { total += sum; cross += leak; }
            });
            return total > 0 ? cross / total : 0;
        }

        /// <summary>H(omega, k) = J(omega, theta(k)) J(omega, theta0)^-1 of one frequency for every transverse mode; <paramref name="power"/> (per mode)
        /// sets the range of the angle table. Returns whether the coefficients depend on the angle.</summary>
        private static bool Matrices(ITransverseBasis basis, InterfaceTerm t, double w, double theta0, bool scalar, double[] power,
            Complex[] hxx, Complex[] hxy, Complex[] hyx, Complex[] hyy)
        {
            int M = basis.M;
            bool radial = basis is RadialBasis, average = scalar || radial, reflect = t.Mode == "reflect", depends = false;
            var cart = basis as CartesianBasis;
            double sx = t.B11, sy = t.B12, px = t.B21, py = t.B22;
            double wave = ThinFilm.ComplexIndex(t.Before, w).Real * w / C;
            double c0 = Math.Cos(theta0), s0 = Math.Sin(theta0);
            Coefficients(t, w, theta0, reflect, out var a0, out var b0);
            double peak = 0;
            for (int m = 0; m < M; m++) peak = Math.Max(peak, power[m]);
            double lo = double.PositiveInfinity, hi = double.NegativeInfinity;
            var theta = new double[M]; var alpha = new double[M];
            for (int m = 0; m < M; m++)
            {
                double cx, cy;
                if (radial) { cx = 0; cy = Math.Sqrt(basis.K2[m]) / wave; }
                else { cx = basis.Kx[m] / wave; cy = cart.Ky[m] / wave; }
                double cs = radial ? 0 : cx * sx + cy * sy, ct = radial ? cy : cx * px + cy * py;
                double cz = Math.Sqrt(Math.Max(0, 1 - cs * cs - ct * ct));
                double inPlane = ct * c0 + cz * s0, across = cs * c0;
                double th = Math.Atan2(Math.Sqrt(inPlane * inPlane + cs * cs), cz * c0 - ct * s0);
                theta[m] = Math.Min(th, Math.PI / 2 - 1e-6);
                alpha[m] = radial ? 0 : Math.Atan2(-across, inPlane);
                if (power[m] > ModeFloor * peak) { lo = Math.Min(lo, theta[m]); hi = Math.Max(hi, theta[m]); }
            }
            if (!(hi >= lo)) { lo = hi = Math.Abs(theta0); }
            int nodes = hi - lo > 1e-9 ? Angles : 1;
            double step = nodes > 1 ? (hi - lo) / (nodes - 1) : 0;
            var ra = new Complex[nodes]; var rb = new Complex[nodes];
            for (int j = 0; j < nodes; j++)
            {
                Coefficients(t, w, lo + j * step, reflect, out ra[j], out rb[j]);
                if ((ra[j] - a0).Magnitude > 1e-13 || (rb[j] - b0).Magnitude > 1e-13) depends = true;
            }
            // a component reflected (or transmitted) by nothing at the central angle is zero in the 1-D field: nothing to scale
            Complex ia = a0.Magnitude > 1e-9 ? 1 / a0 : 0, ib = b0.Magnitude > 1e-9 ? 1 / b0 : 0;
            Complex mean = (a0 + b0).Magnitude > 1e-9 ? 1 / (a0 + b0) : 0;
            // s and p differ: turning the plane of incidence depolarises even where the coefficients do not change with the angle
            if (!average && (a0 - b0).Magnitude > 1e-13)
                for (int m = 0; m < M; m++) if (Math.Abs(Math.Sin(alpha[m])) > 1e-12 && power[m] > ModeFloor * peak) { depends = true; break; }
            for (int m = 0; m < M; m++)
            {
                Complex a, b;
                if (nodes == 1) { a = ra[0]; b = rb[0]; }
                else
                {
                    double u = (Math.Max(lo, Math.Min(hi, theta[m])) - lo) / step;
                    int i = Math.Max(1, Math.Min(nodes - 3, (int)Math.Floor(u)));
                    double d = u - i;
                    double wm = -d * (d - 1) * (d - 2) / 6, w0 = (d + 1) * (d - 1) * (d - 2) / 2, w1 = -(d + 1) * d * (d - 2) / 2, w2 = (d + 1) * d * (d - 1) / 6;
                    a = wm * ra[i - 1] + w0 * ra[i] + w1 * ra[i + 1] + w2 * ra[i + 2];
                    b = wm * rb[i - 1] + w0 * rb[i] + w1 * rb[i + 1] + w2 * rb[i + 2];
                }
                if (average)
                {
                    hxx[m] = hyy[m] = scalar ? (a + b) * mean : 0.5 * (a * ia + b * ib);
                    hxy[m] = hyx[m] = 0;
                }
                else
                {
                    // J(k) = a s's' + b p'p' with the plane of incidence turned by alpha; J0^-1 = ss/a0 + pp/b0
                    double ca = Math.Cos(alpha[m]), si = Math.Sin(alpha[m]);
                    double s1 = ca * sx + si * px, s2 = ca * sy + si * py, p1 = -si * sx + ca * px, p2 = -si * sy + ca * py;
                    Complex jxx = a * s1 * s1 + b * p1 * p1, jxy = a * s1 * s2 + b * p1 * p2, jyy = a * s2 * s2 + b * p2 * p2;
                    Complex ixx = ia * sx * sx + ib * px * px, ixy = ia * sx * sy + ib * px * py, iyy = ia * sy * sy + ib * py * py;
                    hxx[m] = jxx * ixx + jxy * ixy; hxy[m] = jxx * ixy + jxy * iyy;
                    hyx[m] = jxy * ixx + jyy * ixy; hyy[m] = jxy * ixy + jyy * iyy;
                }
            }
            return depends;
        }

        private static void Coefficients(InterfaceTerm t, double omega, double theta, bool reflect, out Complex s, out Complex p)
        {
            var c = t.CoefficientsAt(omega, theta);
            s = reflect ? c.Rs : c.Ts; p = reflect ? c.Rp : c.Tp;
        }

        private static double Power(Complex z) => z.Real * z.Real + z.Imaginary * z.Imaginary;
        private static Complex Unit(Complex z) => z / z.Magnitude;

        private static void Bracket(double[] samples, double w, out int f0, out int f1, out double u)
        {
            int nf = samples.Length;
            if (nf == 1 || w <= samples[0]) { f0 = f1 = 0; u = 0; return; }
            if (w >= samples[nf - 1]) { f0 = f1 = nf - 1; u = 0; return; }
            int lo = 0, hi = nf - 1;
            while (hi - lo > 1) { int mid = (lo + hi) / 2; if (samples[mid] <= w) lo = mid; else hi = mid; }
            f0 = lo; f1 = hi; u = (w - samples[lo]) / (samples[hi] - samples[lo]);
        }

        private static int Nearest(double[] omega, double w)
        {
            int best = 0;
            for (int i = 1; i < omega.Length; i++) if (Math.Abs(omega[i] - w) < Math.Abs(omega[best] - w)) best = i;
            return best;
        }
    }
}
