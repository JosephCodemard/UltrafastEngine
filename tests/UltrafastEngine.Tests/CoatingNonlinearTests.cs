// CoatingNonlinearTests.cs -- work package K8a: the Level 1 nonlinear coating (core Physics/ThinFilmFields.cs CoatingNonlinearity, fitting plugin
// `coating` operator, plugins/fitting/src/CoatingNonlinear.cs; docs/plugins/coatings.md#level-1-nonlinear-coating).
// References: (1) the Level 1 weight n2 Leff(omega) = sum n2 int eta(z, omega_c) w(z, omega) dz against a brute-force sliced transfer matrix (every layer cut
// into sublayers, each with dn = n2 I eta(z), the change of arg r by central differences) -- independent of the perturbation formula; (2) a layer
// matched to the incident medium in front of a perfect conductor: 6 k n2 I L (two passes of SPM, each with twice the cross-phase of the counter-propagating
// wave) and the full output field of a core bulk element with n2 L six times larger; (3) the K-photon density of a flat-top pulse, sigma_K rho_n (eta I)^K T,
// with the eta^K integral of the stack by direct quadrature; (4) the stack route equals the table route; (5) CPU / GPU parity (GpuTests).
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Materials;
using UltrafastEngine.Physics;
using UltrafastEngine.Plugins.Coatings;
using UltrafastEngine.Serialization;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Coatings: Level 1 nonlinear coating (K8a)")]
    public class CoatingNonlinearTests
    {
        private const double Lam = 1030e-9;

        private static Material M(double n, double k = 0, string name = null) => Stack.Constant(n, k, name);

        /// <summary>arg r of the stack with every layer cut into <paramref name="slices"/> sublayers whose index is n + s dn(z), dn = n2 I eta(z) at the sublayer
        /// centre; eta from the carrier field. Returns (phi(+s) - phi(-s)) / 2 at frequency omega.</summary>
        private static double SlicedPhase(Material inc, Material sub, List<FilmLayer> layers, double[] n2, double intensity, double thetaRad, bool p, double omegaC, double omega, int slices)
        {
            var sc = ThinFilmFields.Solve(inc, sub, layers, omegaC, inc.IndexAt(omegaC) * Math.Sin(thetaRad), p);
            double n0 = inc.IndexAt(omegaC), s0 = p ? Math.Cos(thetaRad) : 1;   // the solver's fields are relative to a unit tangential incident amplitude
            double Phase(double sign)
            {
                var cut = new List<FilmLayer>();
                for (int l = 0; l < layers.Count; l++)
                {
                    double d = layers[l].ThicknessM, n = layers[l].Material.IndexAt(omegaC);
                    for (int j = 0; j < slices; j++)
                    {
                        // y is measured from the layer bottom; the stack lists layers from the top, so the top sublayer is y near d
                        double y = d * (slices - j - 0.5) / slices;
                        double eta = n / n0 * s0 * s0 * sc.Layers[l].IntensityAt(y);
                        cut.Add(new FilmLayer { Material = M(n + sign * n2[l] * intensity * eta), ThicknessM = d / slices });
                    }
                }
                var r = ThinFilm.Evaluate(omega, thetaRad, ThinFilm.ComplexIndex(inc, omega), ThinFilm.ComplexIndex(sub, omega), cut);
                return p ? r.Rp.Phase : r.Rs.Phase;
            }
            double a = Phase(1), b = Phase(-1);
            double dphi = a - b; while (dphi > Math.PI) dphi -= 2 * Math.PI; while (dphi < -Math.PI) dphi += 2 * Math.PI;
            return dphi / 2;
        }

        private static List<FilmLayer> QuarterWave(Material h, Material l, int pairs, double lam)
        {
            var w = W(lam); var s = new List<FilmLayer>();
            for (int i = 0; i < pairs; i++) { s.Add(new FilmLayer { Material = h, ThicknessM = lam / (4 * h.IndexAt(w)) }); s.Add(new FilmLayer { Material = l, ThicknessM = lam / (4 * l.IndexAt(w)) }); }
            s.Add(new FilmLayer { Material = h, ThicknessM = lam / (4 * h.IndexAt(w)) });
            return s;
        }

        /// <summary>A chirped stack: pairs whose Bragg wavelength runs linearly from 950 to 1110 nm.</summary>
        private static List<FilmLayer> Chirped(Material h, Material l, int pairs)
        {
            var s = new List<FilmLayer>();
            for (int i = 0; i < pairs; i++)
            {
                double lb = 950e-9 + (1110e-9 - 950e-9) * i / (pairs - 1);
                s.Add(new FilmLayer { Material = h, ThicknessM = lb / (4 * h.IndexAt(W(lb))) }); s.Add(new FilmLayer { Material = l, ThicknessM = lb / (4 * l.IndexAt(W(lb))) });
            }
            return s;
        }

        [Test(Category = "coatings", Reference = "brute force: the change of arg r of a sliced transfer matrix (400 sublayers per layer, dn = n2 I eta(z) per sublayer) equals (omega / c) I n2Leff(omega) of the first-order Level 1 weight, at the carrier and 3 % off it, for a quarter-wave stack, a chirped stack and a layer on a near-perfect conductor; s at 0 and 30 degrees, p at 30 degrees", Tolerance = "2e-4 relative (measured 5e-5 for the 1.2 um layer, below 1e-6 for the stacks: midpoint slicing)")]
        public void LevelOneWeight_EqualsTheSlicedTransferMatrix()
        {
            var H = M(2.1, 0, "H"); var Lo = M(1.45, 0, "L"); var air = M(1.0, 0, "air"); var sub = M(1.45, 0, "sub");
            var pec = M(1e-3, 1e4, "conductor");
            var cases = new List<(string name, Material inc, Material sub, List<FilmLayer> layers)>
            {
                ("quarter-wave (HL)^8 H", air, sub, QuarterWave(H, Lo, 8, Lam)),
                ("chirped, 24 pairs", air, sub, Chirped(H, Lo, 24)),
                ("1.2 um layer on a conductor", air, pec, new List<FilmLayer> { new FilmLayer { Material = Lo, ThicknessM = 1.2e-6 } }),
            };
            double wc = W(Lam), I0 = 1e13;
            foreach (var (name, inc, s, layers) in cases)
            {
                var n2 = layers.Select(x => ReferenceEquals(x.Material, H) ? 7e-19 : 2.5e-20).ToArray();
                foreach (var (theta, p) in new[] { (0.0, false), (30.0, false), (30.0, true) })
                {
                    double th = theta * Math.PI / 180;
                    foreach (double w in new[] { wc, wc * 1.03 })
                    {
                        var nw = CoatingNonlinearity.Weights(inc, s, layers, n2, th, p, wc, new[] { w });
                        double level1 = w / C * I0 * nw.N2LeffM3PerW[0];
                        double brute = SlicedPhase(inc, s, layers, n2, I0, th, p, wc, w, 400);
                        Assert.Greater(Math.Abs(brute), 1e-7, name + ": a measurable phase");
                        Assert.Close(brute, level1, 2e-4, 0, name + ", " + (p ? "p" : "s") + " at " + theta + " deg, omega / omega_c = " + (w / wc).ToString("F2"));
                        if (w == wc) Assert.Close(nw.N2LeffAtCarrier, nw.N2LeffM3PerW[0], 1e-12, 0, name + ": carrier value");
                    }
                }
            }
        }
    }
}
