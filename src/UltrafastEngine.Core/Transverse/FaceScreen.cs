// FaceScreen.cs -- curved faces and conic mirrors as thin phase screens on a transverse field (the carried profile or the full
// field of a spatial element), the glass thickness t(x, y) between two curved faces, and the checks that go with them.
//
//   static class FaceScreen
//     double[] Sag(ITransverseBasis b, FaceSpec face, string where, out bool averaged)   surface height (m) at each grid point (FaceCurvature.Sag);
//                                                    radial grids with Rx != Ry use the mean curvature (averaged = true); a face that ends inside the
//                                                    grid is an error naming the radius
//     double[] Sag(ITransverseBasis b, double radiusM, double kappa, string where)   the same for a round surface given by its radius (mirrors)
//     double OpticalFactor(w, n1, n2, reflect, cosTh0)   n2 - n1 (refraction) or 2 n1 cos(th0) (reflection)
//     void Apply(Complex[] data, double[] omegas, double[] sag, n1, n2, reflect, cosTh0)   data[m * omegas.Length + f] *= exp(i phi)
//     void Apply(TransverseProfile p, double[] sag, n1, n2, reflect, cosTh0)               x and y shapes of a profile
//     void Propagate(TransverseProfile p, double lengthM, index)                            angular-spectrum diffraction exp(i (k_z - k) L)
//     double PhaseStepAtBeamEdgeRad(TransverseProfile p, double[] sag, double factor)      largest screen phase step between neighbours
//     double SagOverBeam(ITransverseBasis b, double[] sag, double radiusM)                 largest |sag| within a radius
//     double ThinElementRatio(sagM, beamRadiusM, n, wavelengthM)                           sag / z_R (glass), z_R = pi w^2 n / lambda
//     double[] Thickness(double[] sagFront, double[] sagBack, int points, double lengthM)  t = d - sag_front + sag_back (not clamped)
//     double BorPulseFrontDelayS(r, wavelength, n, dnDLambda, focalLengthM)              Bor's pulse-front delay of a singlet
//
// Sign (Smith / Zemax: sag > 0 = surface downstream of its vertex, R > 0 = centre of curvature downstream); the field is multiplied by
// exp(i phi), and a focusing lens has phi = -k r^2 / (2 f) (as Optics/SurfaceOptics.cs):
//   refraction from n1 into n2:  phi = -(w / c) (n2(w) - n1(w)) sag(x, y)
//   reflection in n1:            phi = -2 (w / c) n1(w) cos(th0) sag(x, y)   (mirror radius R > 0 focusing: f = R / 2, the engine's mirror sign)
// The screen is the thin-element (projection) approximation: it holds while the field does not diffract over the sag depth
// (sag / z_R << 1). It gives the paraxial focusing exactly and the r^4 sag term, but not the full Seidel spherical aberration of a
// surface, which also depends on the ray angles (docs/reference/components.md#curved-faces). The reflective screen is likewise a projection,
// not the exact ray path: a paraboloid (kappa = -1) gets exactly -k r^2 / (2 f), while the wave converging to its focus is -k (sqrt(f^2 + r^2) - f),
// so under the exact propagator it shows W040 = -r^4 / (8 f^3) (a real paraboloid has none); a sphere gets -1.25 r^4 / R^3 against the Seidel
// r^4 / (4 R^3). Negligible for long radii (f = 50 mm, r = 5 mm: 0.6 wavelengths at 1030 nm); the exact OPD is a roadmap item.
// Reference: Goodman, Introduction to Fourier Optics, 5.1; Bor, Opt. Lett. 14, 119 (1989) (pulse-front delay of a lens).

using System;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using UltrafastEngine.Numerics;
using UltrafastEngine.Optics;

namespace UltrafastEngine.Transverse
{
    public static class FaceScreen
    {
        private const double C = PhysicalConstants.SpeedOfLightMPerS;

        /// <summary>Sag (m) of a face at each grid point. On a radial grid (x = r, y = 0) a face with Rx != Ry takes the mean curvature
        /// (1 / Rx + 1 / Ry) / 2 and <paramref name="averaged"/> is true. Throws where the surface ends inside the grid.</summary>
        public static double[] Sag(ITransverseBasis b, FaceSpec face, string where, out bool averaged)
        {
            double cx = double.IsInfinity(face.RadiusXM) ? 0 : 1 / face.RadiusXM, cy = double.IsInfinity(face.RadiusYM) ? 0 : 1 / face.RadiusYM;
            averaged = false;
            if (b is RadialBasis && cx != cy) { averaged = true; cx = cy = 0.5 * (cx + cy); }
            return SagAt(b, cx, cy, face.ConicConstant, where);
        }

        /// <summary>Sag (m) of a round conic surface of radius <paramref name="radiusM"/> and conic constant <paramref name="kappa"/> at each grid point.</summary>
        public static double[] Sag(ITransverseBasis b, double radiusM, double kappa, string where)
        {
            double c = double.IsInfinity(radiusM) ? 0 : 1 / radiusM;
            return SagAt(b, c, c, kappa, where);
        }

        private static double[] SagAt(ITransverseBasis b, double cx, double cy, double kappa, string where)
        {
            var s = new double[b.M];
            for (int m = 0; m < b.M; m++)
            {
                s[m] = FaceCurvature.Sag(cx, cy, kappa, b.X[m], b.Y[m]);
                if (double.IsNaN(s[m]))
                    throw new InvalidOperationException(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "{0}: the curved surface ends at a radius of {1:G4} mm, inside the transverse grid (a point at {2:G4} mm). Reduce the grid extent (transverse.radiusM / halfWidthM) or use a longer radius of curvature.",
                        where, FaceCurvature.SurfaceEndsAtRadius(Math.Max(Math.Abs(cx), Math.Abs(cy)), kappa) * 1e3, b.Radius[m] * 1e3));
            }
            return s;
        }

        /// <summary>Optical path per unit sag: n2 - n1 for refraction from n1 into n2, 2 n1 cos(th0) for reflection in n1.</summary>
        public static double OpticalFactor(double w, Func<double, double> n1, Func<double, double> n2, bool reflect, double cosTh0) =>
            reflect ? 2 * n1(w) * cosTh0 : n2(w) - n1(w);

        /// <summary>Multiplies data[m * omegas.Length + f] by exp(i phi), phi = -(w / c) (optical factor) sag[m]; frequencies at or below 0 and
        /// those where an index is undefined are left alone. The layout is that of a profile ([m * nf + f]) and of a full field ([m * n + i]).</summary>
        public static void Apply(Complex[] data, double[] omegas, double[] sag, Func<double, double> n1, Func<double, double> n2, bool reflect, double cosTh0)
        {
            if (data == null) return;
            int nf = omegas.Length, M = sag.Length;
            var a = new double[nf];
            for (int f = 0; f < nf; f++)
            {
                double w = omegas[f];
                double fac = w > 0 ? OpticalFactor(w, n1, n2, reflect, cosTh0) : double.NaN;
                a[f] = double.IsNaN(fac) ? 0 : -w / C * fac;
            }
            Parallel.For(0, M, m =>
            {
                double s = sag[m];
                if (s == 0) return;
                int o = m * nf;
                for (int f = 0; f < nf; f++) if (a[f] != 0) data[o + f] *= Complex.FromPolarCoordinates(1, a[f] * s);
            });
        }

        /// <summary>Applies the screen to both polarisation shapes of a profile (in place).</summary>
        public static void Apply(TransverseProfile p, double[] sag, Func<double, double> n1, Func<double, double> n2, bool reflect, double cosTh0)
        {
            Apply(p.Data, p.Omega, sag, n1, n2, reflect, cosTh0);
            Apply(p.DataY, p.Omega, sag, n1, n2, reflect, cosTh0);
        }

        /// <summary>Diffraction of a profile over <paramref name="lengthM"/> in a medium of index n(w): exp(i (k_z - k) L) per mode, k_z = sqrt(k^2 - k_perp^2)
        /// (evanescent modes decay). The phase k L common to every mode is the 1-D spectrum's (the element's bulk term).</summary>
        public static void Propagate(TransverseProfile p, double lengthM, Func<double, double> index)
        {
            if (!(lengthM > 0)) return;
            var B = p.Basis; int nf = p.Omega.Length, M = B.M;
            var prop = new Complex[M * nf];
            Parallel.For(0, M, m =>
            {
                double k2 = B.K2[m];
                for (int f = 0; f < nf; f++)
                {
                    double w = p.Omega[f], k = index(w) * w / C;
                    Complex d = k2 < k * k ? new Complex(0, Math.Sqrt(k * k - k2) - k) : new Complex(-Math.Sqrt(k2 - k * k), -k);
                    prop[m * nf + f] = Complex.Exp(d * lengthM);
                }
            });
            foreach (var data in new[] { p.Data, p.DataY })
            {
                if (data == null) continue;
                B.ToK(data, nf);
                for (int k = 0; k < data.Length; k++) data[k] *= prop[k];
                B.ToSpace(data, nf);
            }
        }

        /// <summary>Largest phase step (rad) of the screen between neighbouring grid points inside the beam edge (1.5 second-moment radii) at the
        /// main stored frequency, for an optical factor <paramref name="factor"/> (n2 - n1 or 2 n1 cos th0). Above pi the screen is aliased.</summary>
        public static double PhaseStepAtBeamEdgeRad(TransverseProfile p, double[] sag, double factor)
        {
            var B = p.Basis; double w = p.Omega[p.MainSample], a = Math.Abs(w / C * factor);
            var (wx, wy) = p.SecondMomentRadius();
            double edge = 1.5 * Math.Max(wx, double.IsNaN(wy) ? wx : wy);
            if (!(edge > 0) || a == 0) return 0;
            double worst = 0;
            if (B is CartesianBasis cb)
            {
                for (int ix = 0; ix < cb.Nx; ix++)
                    for (int iy = 0; iy < cb.Ny; iy++)
                    {
                        int m = ix * cb.Ny + iy;
                        if (B.Radius[m] > edge) continue;
                        if (ix + 1 < cb.Nx) worst = Math.Max(worst, Math.Abs(sag[m + cb.Ny] - sag[m]));
                        if (iy + 1 < cb.Ny) worst = Math.Max(worst, Math.Abs(sag[m + 1] - sag[m]));
                        if (ix > 0) worst = Math.Max(worst, Math.Abs(sag[m - cb.Ny] - sag[m]));
                        if (iy > 0) worst = Math.Max(worst, Math.Abs(sag[m - 1] - sag[m]));
                    }
            }
            else
            {
                var order = Enumerable.Range(0, B.M).OrderBy(m => B.Radius[m]).ToArray();
                for (int j = 1; j < order.Length; j++)
                {
                    worst = Math.Max(worst, Math.Abs(sag[order[j]] - sag[order[j - 1]]));
                    if (B.Radius[order[j]] >= edge) break;
                }
            }
            return a * worst;
        }

        /// <summary>Largest |sag| (m) at the grid points within <paramref name="radiusM"/> of the axis.</summary>
        public static double SagOverBeam(ITransverseBasis b, double[] sag, double radiusM)
        {
            double s = 0;
            for (int m = 0; m < b.M; m++) if (b.Radius[m] <= radiusM) s = Math.Max(s, Math.Abs(sag[m]));
            return s;
        }

        /// <summary>Validity of a thin screen: the sag over the beam divided by the Rayleigh range in the glass, z_R = pi w^2 n / lambda.
        /// Below about 0.05 the field does not diffract appreciably over the sag depth.</summary>
        public static double ThinElementRatio(double sagM, double beamRadiusM, double n, double wavelengthM) =>
            sagM / (Math.PI * beamRadiusM * beamRadiusM * n / wavelengthM);

        /// <summary>Glass thickness between two faces at each point: t = d - sag_front + sag_back (either sag may be null for a flat face).</summary>
        public static double[] Thickness(double[] sagFront, double[] sagBack, int points, double lengthM)
        {
            var t = new double[points];
            for (int m = 0; m < points; m++) t[m] = lengthM - (sagFront?[m] ?? 0) + (sagBack?[m] ?? 0);
            return t;
        }

        /// <summary>
        /// Pulse-front delay of a singlet at radius r (s), r^2 lambda (-dn/dlambda) / (2 c f (n - 1)) (Bor, Opt. Lett. 14, 119 (1989)): relative to the
        /// axis, the pulse front at radius r is AHEAD of the phase front by this amount (positive for normal dispersion and a positive lens): the axis
        /// crosses the most glass, where the group delay exceeds the phase delay by t (n_g - n) / c. In the engine's convention (the field times
        /// exp(i phi), delay = +dphi/domega, phase delay +phi/omega) (group - phase delay)(r) - (group - phase delay)(0) = -this value. f (n - 1) is the
        /// lens's geometry, 1 / (1 / R1 - 1 / R2) for a thin lens in vacuum or air.
        /// </summary>
        public static double BorPulseFrontDelayS(double r, double wavelengthM, double n, double dnDLambda, double focalLengthM) =>
            r * r * wavelengthM * -dnDLambda / (2 * C * focalLengthM * (n - 1));
    }
}
