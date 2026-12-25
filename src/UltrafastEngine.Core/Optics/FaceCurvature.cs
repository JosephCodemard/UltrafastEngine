// FaceCurvature.cs -- the optical power of a curved, possibly tilted refracting face, for the tracked Gaussian beam.
//
//   static class FaceCurvature
//     (double Px, double Py) SurfacePowers(n1, n2, theta1, rx, ry)   powers (1/m, reduced) to apply after the tilted-interface magnification
//     double Sag(cx, cy, kappa, x, y)   surface height z (m) of a conic face at the transverse point (x, y); NaN beyond the end of the surface
//     double SurfaceEndsAtRadius(c, kappa)   the radius (m) where a conic surface of curvature c ends (+infinity: it does not end)
//     ThickLensData ThickLens(n, nMedium, r1, r2, d)   effective, back and front focal lengths and principal planes of a thick lens
//     double ShiftFactor(q1, q2, s, w, lambda)         factor on the field overlap of the same pair from a displacement s along one axis
//     double GaussianOverlap(Complex q1, Complex q2)   power coupling 4 Im(p1) Im(p2) / |p1 - conj(p2)|^2 (p = 1 / q) of two round Gaussian beams
//                                                      with these q in the same plane and medium; per axis, the power coupling of an elliptical
//                                                      pair is sqrt(eta_x eta_y) (the ghost overlap of curved faces, Engine/CompilerComponents.cs)
//
// Coddington's equations for a spherical surface of radius R refracting from n1 into n2 at the angle of incidence theta1
// (Smith / Zemax sign: R > 0 when the centre of curvature lies downstream):
//   sagittal   n2 / s2 - n1 / s1 = (n2 cos th2 - n1 cos th1) / R
//   tangential n2 cos^2(th2) / t2 - n1 cos^2(th1) / t1 = (n2 cos th2 - n1 cos th1) / R
// In ABCD form the tangential matrix is [[cos th2 / cos th1, 0], [-Delta / (R cos th1 cos th2), cos th1 / cos th2]]; splitting it into the
// magnification diag(a, 1/a), a = cos th2 / cos th1 (applied first, by BeamState.TiltedInterface), followed by a thin lens applied AFTER it,
// [[1, 0], [-P', 1]] diag(a, 1/a) = [[a, 0], [-P' a, 1/a]], gives the tangential power P' = Delta / (R cos th1 cos th2) / a = Delta / (R cos^2 th2);
// the sagittal matrix is [[1, 0], [-Delta / R, 1]]. At normal incidence both are (n2 - n1) / R.
// Reference: docs/reference/components.md#curved-faces; Born & Wolf 6.4; Kogelnik et al., IEEE JQE 8, 373 (1972).

using System;
using System.Numerics;

namespace UltrafastEngine.Optics
{
    public static class FaceCurvature
    {
        /// <summary>Tangential (x) and sagittal (y) power of one face, 1/m; 0 for a flat plane. theta1 is the signed angle of incidence.</summary>
        public static (double Px, double Py) SurfacePowers(double n1, double n2, double theta1, double rx, double ry)
        {
            double s2 = n1 * Math.Sin(theta1) / n2;
            double c1 = Math.Cos(theta1), c2 = Math.Sqrt(Math.Max(0, 1 - s2 * s2));
            double delta = n2 * c2 - n1 * c1;
            double px = double.IsInfinity(rx) ? 0 : delta / (rx * c2 * c2);
            double py = double.IsInfinity(ry) ? 0 : delta / ry;
            return (px, py);
        }

        /// <summary>
        /// Sag (height of the surface from its vertex plane, m, Smith sign: positive towards downstream for a centre of curvature
        /// downstream) of a conic face at the transverse point (x, y):
        /// z = (cx x^2 + cy y^2) / (1 + sqrt(1 - (1 + kappa) (cx^2 x^2 + cy^2 y^2))), cx = 1 / Rx and cy = 1 / Ry (0 for a flat plane),
        /// kappa the conic constant (0 sphere, -1 paraboloid, below -1 hyperboloid, between -1 and 0 prolate ellipsoid, above 0 oblate
        /// ellipsoid). Radial grids use x = r, y = 0, cx = cy. The formula is a conic only for cx = cy; with cx != cy and kappa != 0 it is
        /// an approximation, and the compiler rejects that case. Returns NaN where the square-root argument is negative (the surface has
        /// ended; <see cref="SurfaceEndsAtRadius"/> names where). Sphere: R - sqrt(R^2 - r^2); paraboloid: r^2 / (2 R);
        /// leading deviation from the sphere (1 + kappa) r^4 / (8 R^3) (Born &amp; Wolf, 1999, sec. 4.4; Welford, Aberrations of Optical
        /// Systems, 1986, ch. 4).
        /// </summary>
        public static double Sag(double cx, double cy, double kappa, double x, double y)
        {
            double s = cx * cx * x * x + cy * cy * y * y;
            double arg = 1 - (1 + kappa) * s;
            if (arg < 0) return double.NaN;
            return (cx * x * x + cy * y * y) / (1 + Math.Sqrt(arg));
        }

        /// <summary>The radius (m) where a conic surface of curvature c = 1 / R (sign ignored) and conic constant kappa ends:
        /// 1 / (|c| sqrt(1 + kappa)) for kappa above -1 (the sphere ends at |R|); +infinity for a flat surface or kappa of -1 or below
        /// (paraboloid, hyperboloid: the surface continues to any radius).</summary>
        public static double SurfaceEndsAtRadius(double c, double kappa)
        {
            if (c == 0 || kappa <= -1) return double.PositiveInfinity;
            return 1 / (Math.Abs(c) * Math.Sqrt(1 + kappa));
        }

        /// <summary>
        /// Power coupling of two round Gaussian beams with (reduced or real, both alike) beam parameters q1 and q2 in the same plane:
        /// eta = 4 Im(p1) Im(p2) / |p1 - conj(p2)|^2 with p = 1 / q (Kogelnik, Appl. Opt. 4, 1562 (1965); Siegman, Lasers, ch. 16).
        /// Flat coincident waists w1, w2: eta = 4 / (w1 / w2 + w2 / w1)^2; equal waists displaced by dz: 1 / (1 + (dz / 2 zR)^2). For one axis
        /// of an elliptical beam the same formula is the square of the 1-D overlap: the two-axis power coupling is sqrt(eta_x eta_y).
        /// </summary>
        public static double GaussianOverlap(Complex q1, Complex q2)
        {
            Complex p1 = 1 / q1, p2 = 1 / q2;
            var d = p1 - Complex.Conjugate(p2);
            return 4 * p1.Imaginary * p2.Imaginary / (d.Real * d.Real + d.Imaginary * d.Imaginary);
        }

        /// <summary>What a displacement s along one transverse axis multiplies the field overlap of two Gaussian beams with the reduced
        /// parameters q1 and q2 (in one plane) by: exp(-pi s^2 (Im q1 + Im q2) / (lambda |q2 - conj(q1)|^2)). For q2 = q1 + B (free path) the
        /// exponent is -s^2 / (2 w0^2 (1 + (B / 2 zR)^2)), w0 the waist radius of q1 (not its local radius). <paramref name="radiusM"/>
        /// replaces w0 (NaN: the waist of q1). The overlap without displacement is <see cref="GaussianOverlap"/>^(1/4) per axis.</summary>
        public static double ShiftFactor(Complex q1, Complex q2, double shiftM, double radiusM, double lambdaM)
        {
            if (shiftM == 0) return 1;
            double y1 = Math.Abs(q1.Imaginary), y2 = Math.Abs(q2.Imaginary), re = q2.Real - q1.Real;
            double w2 = double.IsNaN(radiusM) ? lambdaM * y1 / Math.PI : radiusM * radiusM;
            return Math.Exp(-shiftM * shiftM * y1 * (y1 + y2) / (w2 * (re * re + (y1 + y2) * (y1 + y2))));
        }

        /// <summary>The cardinal points of a thick lens (lensmaker equation with the thickness term) in one plane.</summary>
        public struct ThickLensData
        {
            /// <summary>Effective focal length (m, in a medium of index nMedium: nMedium / power); +infinity for zero power.</summary>
            public double EffectiveFocalLengthM;
            /// <summary>Distance from the back vertex to the back focal point, and from the front vertex to the front focal point (m).</summary>
            public double BackFocalLengthM, FrontFocalLengthM;
            /// <summary>Distance of the back principal plane inside the lens from the back vertex, and of the front principal plane inside from the front vertex (m; positive = inside).</summary>
            public double BackPrincipalPlaneM, FrontPrincipalPlaneM;
        }

        /// <summary>
        /// Thick lens of index n and thickness d in a medium of index nm, radii r1 (front) and r2 (back), Smith sign, +infinity = flat.
        /// Powers P1 = (n - nm) / r1, P2 = (nm - n) / r2, P = P1 + P2 - P1 P2 d / n; f = nm / P; BFL = f (1 - P1 d / (n)) and
        /// FFL = f (1 - P2 d / n) (Hecht, Optics 6.1; Self, Appl. Opt. 22, 658 (1983)).
        /// </summary>
        public static ThickLensData ThickLens(double n, double nm, double r1, double r2, double d)
        {
            double p1 = double.IsInfinity(r1) ? 0 : (n - nm) / r1, p2 = double.IsInfinity(r2) ? 0 : (nm - n) / r2;
            double p = p1 + p2 - p1 * p2 * d / n;
            if (p == 0) return new ThickLensData { EffectiveFocalLengthM = double.PositiveInfinity, BackFocalLengthM = double.PositiveInfinity, FrontFocalLengthM = double.PositiveInfinity };
            double f = nm / p;
            return new ThickLensData
            {
                EffectiveFocalLengthM = f,
                BackFocalLengthM = f * (1 - p1 * d / n), FrontFocalLengthM = f * (1 - p2 * d / n),
                BackPrincipalPlaneM = f * p1 * d / n, FrontPrincipalPlaneM = f * p2 * d / n
            };
        }
    }
}
