// KerrLens.cs -- self-focusing of the Gaussian beam of a 1-D element (docs/reference/nonlinear.md#kerr-lens-in-a-1-d-element).
//
// The 1-D pulse model carries a beam that is a fixed function of z. With "kerrLens" the executor builds that beam from the pulse instead:
// each step of the medium is a thin Kerr lens of the pulse's power (the thin-slice formula of CellModeSolver.KerrLensPowerPerM), and
// the second-moment radius of each axis follows the Ermakov equation
//     w'' = Lambda^2 / w^3 - K w,    K = c n2 I0 / (n w_axis^2),  I0 = 2 P / (pi wx wy),    Lambda = M^2 lambda / (pi n)
// (w is the radius, z the length in the medium of index n: a ray in the medium bends by (1/n) d(dn)/dx)
// (c = 1 "secondMoment", c = 4 "paraxial"). For a round beam this has the exact solution w^2 = w0^2 [1 + (1 - P / P_c)(z / zR)^2] with
// P_c = lambda^2 / (2 pi c n n2) (the self-trapping power of the model; Marburger's P_cr is 6 % lower for c = 1).
//
// The beam leaving the element (KerrLensExit: radius, slope dw/dz and Lambda per axis, and the Gouy phase of the element) is a Gaussian beam
// again (thin parabolic lenses keep a Gaussian Gaussian and keep M^2): 1/q^ = n w'/w - i n Lambda / w^2 in reduced form. With beam tracking on,
// the executor carries it to the later elements (Engine/CarriedBeam.cs).
//
// The lensed medium also has an exact ray matrix (the Ermakov equation is the envelope equation of x'' = -K(z) x): the fundamental matrix is
// integrated on the same Runge-Kutta stages and returned in reduced form in KerrLensExit (MatrixX, MatrixY = [A, B / n, n C, D], and the path of
// matrices along z), so that the lens of one beam (an element's own) can act on another beam that arrives (GouyStep).
//
// Main class: KerrLens (static). Integrate(GaussianBeam, n2, indexN, powerW, lengthM, c, out collapsedAtM, out KerrLensExit exit) returns the
// beam along z as a SampledBeam. Limits: one power for the whole element (the power at its entry), a Gaussian base beam, no feedback of the
// lens on the power.
using System;

namespace UltrafastEngine.Physics
{
    /// <summary>The beam at the exit of a Kerr-lensed element: 1/e^2 radius (m) and its slope dw/dz per axis, Lambda = w0^2 / zR (m) of the base
    /// beam (M^2 lambda0 / (pi n)), and the on-axis Gouy phase of the element (rad, the convention of BeamState.GouyRad).</summary>
    public struct KerrLensExit
    {
        public double RadiusXM, RadiusYM, SlopeX, SlopeY, LambdaXM, LambdaYM, GouyRad;
        public bool Collapsed;
        /// <summary>Reduced ray matrix [A, B, C, D] of the lensed medium per axis (q^ = q / n; free length L gives [1, L / n, 0, 1]), from the
        /// entrance to the exit.</summary>
        public double[] MatrixX, MatrixY;
        /// <summary>The same matrices at every output sample along z (the first is the identity), used to sum a Gouy phase without a wrap.</summary>
        public double[][] PathX, PathY;

        /// <summary>The on-axis Gouy phase (rad, the convention of <see cref="Optics.BeamState.GouyRad"/>) that the lensed medium adds to a beam of
        /// reduced entrance parameters <paramref name="qx"/>, <paramref name="qy"/>: 1/2 arg(A + B / q^) per axis, followed along z.</summary>
        public double GouyStep(System.Numerics.Complex qx, System.Numerics.Complex qy) => Phase(PathX, qx) + Phase(PathY, qy);

        private static double Phase(double[][] path, System.Numerics.Complex q)
        {
            double sum = 0, last = 0;
            foreach (var m in path)
            {
                double a = (m[0] + m[1] / q).Phase, d = a - last;
                while (d > Math.PI) d -= 2 * Math.PI;
                while (d <= -Math.PI) d += 2 * Math.PI;
                sum += d; last = a;
            }
            return 0.5 * sum;
        }
    }

    public static class KerrLens
    {
        /// <summary>The factor c of the thin-lens formula: 1 for "secondMoment", 4 for "paraxial".</summary>
        public static double LensFactor(string lensModel) => lensModel == "paraxial" ? 4.0 : 1.0;

        /// <summary>Radii along an element of length <paramref name="lengthM"/> of a Gaussian beam that sees the Kerr lens of the constant power
        /// <paramref name="powerW"/> in a medium of nonlinear index <paramref name="n2"/> (m^2/W) and linear index <paramref name="indexN"/>. <paramref name="collapsedAtM"/> is the z where
        /// the model collapses (radius below 1e-3 of the entry radius) or NaN; the radius is then held at that floor.</summary>
        public static SampledBeam Integrate(GaussianBeam b, double n2, double indexN, double powerW, double lengthM, double lensFactor, out double collapsedAtM, int intervals = 800)
            => Integrate(b, n2, indexN, powerW, lengthM, lensFactor, out collapsedAtM, out _, intervals);

        /// <summary>As the other overload, and <paramref name="exit"/> holds the beam at the exit (radius, slope, Lambda per axis) and the
        /// on-axis Gouy phase the element adds, -1/2 sum over the axes of the integral of Lambda / w^2 dz (the sign of <see cref="Optics.BeamState.GouyRad"/>).</summary>
        public static SampledBeam Integrate(GaussianBeam b, double n2, double indexN, double powerW, double lengthM, double lensFactor, out double collapsedAtM, out KerrLensExit exit, int intervals = 800)
        {
            collapsedAtM = double.NaN;
            double lamX = b.W0X * b.W0X / b.ZrX, lamY = b.W0Y * b.W0Y / b.ZrY;   // Lambda = w0^2 / zR
            double wx = b.RadiusX(0), wy = b.RadiusY(0);
            double vx = b.W0X * b.W0X * (0 - b.ZwX) / (b.ZrX * b.ZrX * wx), vy = b.W0Y * b.W0Y * (0 - b.ZwY) / (b.ZrY * b.ZrY * wy);   // dw/dz of the free beam
            double floorX = 1e-3 * wx, floorY = 1e-3 * wy;
            var z = new double[intervals + 1]; var rx = new double[intervals + 1]; var ry = new double[intervals + 1];
            z[0] = 0; rx[0] = wx; ry[0] = wy;
            double dzOut = lengthM / intervals;
            // sub-steps: resolve the free-beam length scale and the lens
            int sub = Math.Max(1, (int)Math.Ceiling(dzOut / (0.02 * Math.Min(b.ZrX, b.ZrY))));
            sub = Math.Min(sub, 200);
            double h = dzOut / sub;
            double kx = lensFactor * n2 * 2 * powerW / (Math.PI * indexN);   // K_axis = kx / (wx wy w_axis^2)
            void Acc(double x, double y, out double ax, out double ay, out double qx, out double qy)
            {
                double i0 = 2 * powerW / (Math.PI * x * y);
                ax = lamX * lamX / (x * x * x) - lensFactor * n2 * i0 / (indexN * x);
                ay = lamY * lamY / (y * y * y) - lensFactor * n2 * i0 / (indexN * y);
                qx = kx / (x * y * x * x); qy = kx / (x * y * y * y);
            }
            // fundamental matrix of x'' = -K(z) x per axis: (a, c) and (b, d) are two solutions with their slopes
            double ax1 = 1, cx = 0, bx = 0, dx = 1, ay1 = 1, cy = 0, by = 0, dy = 1;
            void Ray(ref double u, ref double du, double k1, double k2, double k3, double k4)
            {
                double u2 = u + 0.5 * h * du, du2 = du - 0.5 * h * k1 * u;
                double u3 = u + 0.5 * h * du2, du3 = du - 0.5 * h * k2 * u2;
                double u4 = u + h * du3, du4 = du - h * k3 * u3;
                double un = u + h / 6 * (du + 2 * du2 + 2 * du3 + du4);
                du -= h / 6 * (k1 * u + 2 * k2 * u2 + 2 * k3 * u3 + k4 * u4);
                u = un;
            }
            var pathX = new double[intervals + 1][]; var pathY = new double[intervals + 1][];
            pathX[0] = new[] { 1.0, 0, 0, 1 }; pathY[0] = new[] { 1.0, 0, 0, 1 };
            bool dead = false;
            double psi = 0;   // d psi / dz = Lambda / w^2 per axis, on the same stages (the free beam gives atan(z / zR))
            for (int k = 1; k <= intervals; k++)
            {
                for (int s = 0; s < sub && !dead; s++)
                {
                    Acc(wx, wy, out double a1x, out double a1y, out double k1x, out double k1y);
                    double x2 = wx + 0.5 * h * vx, y2 = wy + 0.5 * h * vy, vx2 = vx + 0.5 * h * a1x, vy2 = vy + 0.5 * h * a1y;
                    Acc(x2, y2, out double a2x, out double a2y, out double k2x, out double k2y);
                    double x3 = wx + 0.5 * h * vx2, y3 = wy + 0.5 * h * vy2, vx3 = vx + 0.5 * h * a2x, vy3 = vy + 0.5 * h * a2y;
                    Acc(x3, y3, out double a3x, out double a3y, out double k3x, out double k3y);
                    double x4 = wx + h * vx3, y4 = wy + h * vy3, vx4 = vx + h * a3x, vy4 = vy + h * a3y;
                    Acc(x4, y4, out double a4x, out double a4y, out double k4x, out double k4y);
                    psi += h / 6 * (lamX / (wx * wx) + 2 * lamX / (x2 * x2) + 2 * lamX / (x3 * x3) + lamX / (x4 * x4)
                                  + lamY / (wy * wy) + 2 * lamY / (y2 * y2) + 2 * lamY / (y3 * y3) + lamY / (y4 * y4));
                    Ray(ref ax1, ref cx, k1x, k2x, k3x, k4x); Ray(ref bx, ref dx, k1x, k2x, k3x, k4x);
                    Ray(ref ay1, ref cy, k1y, k2y, k3y, k4y); Ray(ref by, ref dy, k1y, k2y, k3y, k4y);
                    wx += h / 6 * (vx + 2 * vx2 + 2 * vx3 + vx4); wy += h / 6 * (vy + 2 * vy2 + 2 * vy3 + vy4);
                    vx += h / 6 * (a1x + 2 * a2x + 2 * a3x + a4x); vy += h / 6 * (a1y + 2 * a2y + 2 * a3y + a4y);
                    if (!(wx > floorX) || !(wy > floorY))
                    {
                        dead = true; collapsedAtM = z[k - 1] + (s + 1) * h;
                        wx = Math.Max(wx, floorX); wy = Math.Max(wy, floorY);
                        if (double.IsNaN(wx)) wx = floorX; if (double.IsNaN(wy)) wy = floorY;
                    }
                }
                z[k] = k * dzOut; rx[k] = wx; ry[k] = wy;
                pathX[k] = new[] { ax1, bx / indexN, indexN * cx, dx }; pathY[k] = new[] { ay1, by / indexN, indexN * cy, dy };
            }
            exit = new KerrLensExit { RadiusXM = wx, RadiusYM = wy, SlopeX = vx, SlopeY = vy, LambdaXM = lamX, LambdaYM = lamY, GouyRad = -0.5 * psi, Collapsed = dead,
                MatrixX = pathX[intervals], MatrixY = pathY[intervals], PathX = pathX, PathY = pathY };
            return SampledBeam.FromArrays(z, rx, ry);
        }

        /// <summary>The power that sets the lens: the peak power, or the pulse-weighted power sum(P^2) / sum(P) (the lens power of each time slice
        /// is proportional to its P, and the slice carries energy proportional to P).</summary>
        public static double EffectivePowerW(double[] temporalPowerW, string mode)
        {
            if (mode != "pulseWeighted") { double m = 0; foreach (var p in temporalPowerW) if (p > m) m = p; return m; }
            double s1 = 0, s2 = 0; foreach (var p in temporalPowerW) { if (p > 0) { s1 += p; s2 += p * p; } }
            return s1 > 0 ? s2 / s1 : 0;
        }
    }
}
