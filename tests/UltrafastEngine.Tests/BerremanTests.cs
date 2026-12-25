// BerremanTests.cs -- the 4x4 reference solver of the coatings plugin (Berreman, J. Opt. Soc. Am. 62, 502 (1972)) against the core 2x2 transfer
// matrix (isotropic layers), the boundary-condition result of a uniaxial half-space, the rotated Jones matrix of an in-plane birefringent film at
// normal incidence and energy conservation of a lossless gyrotropic film.
using System;
using System.Collections.Generic;
using System.Numerics;
using UltrafastEngine.Materials;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Plugins.Coatings;

namespace UltrafastEngine.Tests
{
    [TestArea("Coatings")]
    public class BerremanTests
    {
        private const double Lambda = 1030e-9;
        private static double Omega => 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / Lambda;
        private static double K0 => 2 * Math.PI / Lambda;

        private static Complex[,] Diagonal(Complex xx, Complex yy, Complex zz) => new[,] { { xx, 0, 0 }, { 0, yy, 0 }, { 0, 0, zz } };

        private static void Near(Complex expected, Complex actual, double tol, string what) =>
            Assert.Less(Complex.Abs(expected - actual), tol, $"{what}: expected {expected}, got {actual}");

        [Test(Reference = "Characteristic-matrix method (core ThinFilm.Evaluate)", Tolerance = "1e-12")]
        public void IsotropicLayers_EqualTheTwoByTwoTransferMatrix()
        {
            var indices = new Complex[] { 2.15, 1.45, new Complex(2.3, 0.05), 1.62 };
            var d = new[] { 119e-9, 178e-9, 71e-9, 240e-9 };
            var layers = new List<FilmLayer>();
            var eps = new Complex[indices.Length][,];
            for (int j = 0; j < indices.Length; j++)
            {
                layers.Add(new FilmLayer { Material = FilmStack.Constant(indices[j].Real, indices[j].Imaginary), ThicknessM = d[j] });
                eps[j] = Diagonal(indices[j] * indices[j], indices[j] * indices[j], indices[j] * indices[j]);
            }
            foreach (double deg in new[] { 0.0, 45.0 })
            {
                double theta = deg * Math.PI / 180;
                var a = ThinFilm.Evaluate(Omega, theta, 1.0, 1.5, layers);
                var b = Berreman4x4.Solve(1.0, 1.5, Math.Sin(theta), K0, eps, d);
                Near(a.Rs, b.Rss, 1e-12, "r_s " + deg); Near(a.Rp, b.Rpp, 1e-12, "r_p " + deg);
                Near(a.Ts, b.Tss, 1e-12, "t_s " + deg); Near(a.Tp, b.Tpp, 1e-12, "t_p " + deg);
                foreach (var cross in new[] { b.Rsp, b.Rps, b.Tsp, b.Tps }) Near(0, cross, 1e-12, "cross term " + deg);
            }
        }

        [Test(Reference = "Boundary conditions of a uniaxial half-space, optic axis along the normal: Y_p = n_o n_e / sqrt(n_e^2 - xi^2)", Tolerance = "1e-12")]
        public void UniaxialHalfSpace_AxisAlongTheNormal_GivesTheAnalyticRp()
        {
            const double no = 1.6, ne = 2.1;
            foreach (double deg in new[] { 30.0, 45.0, 70.0 })
            {
                double theta = deg * Math.PI / 180, xi = Math.Sin(theta), y0 = 1 / Math.Cos(theta);
                double y = no * ne / Math.Sqrt(ne * ne - xi * xi), ys = Math.Sqrt(no * no - xi * xi), y0s = Math.Cos(theta);
                // a film of the same crystal on the half-space must not change the result
                var eps = new[] { Diagonal(no * no, no * no, ne * ne) };
                var r = Berreman4x4.Solve(1.0, double.NaN, xi, K0, eps, new[] { 437e-9 }, null, (no * no, no * no, ne * ne));
                Near(0, Complex.Abs(r.Rpp) - Math.Abs((y0 - y) / (y0 + y)), 1e-12, "|r_p| " + deg);
                Near(0, Complex.Abs(r.Rss) - Math.Abs((y0s - ys) / (y0s + ys)), 1e-12, "|r_s| " + deg);
                var bare = Berreman4x4.Solve(1.0, double.NaN, xi, K0, new Complex[0][,], new double[0], null, (no * no, no * no, ne * ne));
                Near((y0 - y) / (y0 + y), bare.Rpp, 1e-12, "r_p " + deg);
                Near((y0s - ys) / (y0s + ys), bare.Rss, 1e-12, "r_s " + deg);
            }
        }

        [Test(Reference = "Jones matrix of an in-plane birefringent film at normal incidence: rotation of two isotropic transfer matrices", Tolerance = "1e-12")]
        public void InPlaneBirefringence_AtThirtyDegrees_EqualsTheRotatedIsotropicSolutions()
        {
            const double no = 1.6, ne = 2.1, d = 312e-9;
            double a = 30 * Math.PI / 180, c = Math.Cos(a), s = Math.Sin(a);
            Complex o2 = no * no, e2 = ne * ne;
            // extraordinary axis at 30 deg from x (p)
            var eps = new[] { new[,] { { e2 * c * c + o2 * s * s, (e2 - o2) * c * s, 0 }, { (e2 - o2) * c * s, e2 * s * s + o2 * c * c, 0 }, { 0, 0, o2 } } };
            var j = Berreman4x4.Solve(1.0, 1.5, 0, K0, eps, new[] { d });
            var ro = ThinFilm.Evaluate(Omega, 0, 1.0, 1.5, new[] { new FilmLayer { Material = FilmStack.Constant(no), ThicknessM = d } });
            var re = ThinFilm.Evaluate(Omega, 0, 1.0, 1.5, new[] { new FilmLayer { Material = FilmStack.Constant(ne), ThicknessM = d } });
            Near(c * c * re.Rs + s * s * ro.Rs, j.Rpp, 1e-12, "r_pp");
            Near(s * s * re.Rs + c * c * ro.Rs, j.Rss, 1e-12, "r_ss");
            Near(c * s * (re.Rs - ro.Rs), j.Rps, 1e-12, "r_ps");
            Near(c * s * (re.Rs - ro.Rs), j.Rsp, 1e-12, "r_sp");
            Near(c * s * (re.Ts - ro.Ts), j.Tps, 1e-12, "t_ps");
        }

        [Test(Reference = "Energy conservation of a lossless (Hermitian permittivity) film stack", Tolerance = "1e-12")]
        public void LosslessHermitianTensor_AtFortyFiveDegrees_ConservesEnergy()
        {
            var i = Complex.ImaginaryOne;
            var eps = new[]
            {
                new[,] { { 4.4, 0.2 + 0.15 * i, 0.1 - 0.05 * i }, { 0.2 - 0.15 * i, 4.1, 0.12 + 0.3 * i }, { 0.1 + 0.05 * i, 0.12 - 0.3 * i, 4.7 } },
                Diagonal(2.1, 2.1, 2.1),
                new[,] { { 3.0, -0.4 * i, 0 }, { 0.4 * i, 3.3, 0.2 }, { 0, 0.2, 2.8 } }
            };
            var d = new[] { 130e-9, 180e-9, 260e-9 };
            var fields = new Complex[3][];
            var r = Berreman4x4.Solve(1.0, 1.5, Math.Sin(Math.PI / 4), K0, eps, d, fields);
            double s = Sq(r.Rss) + Sq(r.Rps) + Sq(r.Tss) + Sq(r.Tps), p = Sq(r.Rsp) + Sq(r.Rpp) + Sq(r.Tsp) + Sq(r.Tpp);
            Assert.Close(1, s, 1e-12, 0, "s input");
            Assert.Close(1, p, 1e-12, 0, "p input");
            Assert.Greater(Complex.Abs(r.Rps), 1e-3, "the tensor couples s and p");
        }

        private static double Sq(Complex z) => z.Real * z.Real + z.Imaginary * z.Imaginary;
    }
}
