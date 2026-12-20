// CrystalWalkOffTests: spatial walk-off of the extraordinary second harmonic in a birefringent crystal on the cartesian grid.
// Classes: CrystalWalkOffTests. Phase-matched type I SHG in BBO (o -> e) at low conversion: every slice dz of the crystal radiates a second harmonic
// that then walks off by tan(rho) per unit length, so the exit beam is the Gaussian source convolved with a box of width L tan(rho), whose centroid
// is displaced by (L / 2) tan(rho) from the fundamental. rho is computed here from the crystal's principal indices (Sellmeier) and the cut angle:
// tan(rho) = (1/2) n_e(theta)^2 (1/n_e^2 - 1/n_o^2) sin(2 theta) with 1/n_e(theta)^2 = cos^2(theta)/n_o^2 + sin^2(theta)/n_e^2 (Boyd, Nonlinear Optics, 2.3).
using System;
using System.Linq;
using UltrafastEngine.Crystals;
using UltrafastEngine.Serialization;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    /// <summary>Beam walk-off of the extraordinary wave in the cartesian transverse model.</summary>
    [TestArea("χ(2) crystals: spatial walk-off")]
    public class CrystalWalkOffTests
    {
        [Test(Category = "physics", Reference = "Boyd, Nonlinear Optics, sect. 2.3: tan(rho) = (1/2) n_e(theta)^2 (1/n_e^2 - 1/n_o^2) sin(2 theta); centroid of the generated beam (L / 2) tan(rho)", Tolerance = "1 % (centroid displacement)")]
        public void ExtraordinarySecondHarmonic_WalksOffByHalfLTanRho()
        {
            const double lam = 1030e-9, w = 100e-6, halfWidth = 600e-6;
            double L = 2e-3;
            var r = Go(Sys(O("id", "x", "type", "crystal", "crystal", "BBO", "lengthM", L, "interaction", O("process", "shg", "type", "I"), "cut", "auto", "chi3", false,
                "beam", O("kind", "gaussian", "w0M", w), "output", "sh", "transverse", O("model", "cartesian", "nx", 128, "ny", 1, "halfWidthM", halfWidth, "spectralSamples", 3))),
                Spec(Gauss(lam, 500e-15, 1e-10), O("physics", O("selfSteepening", false))));
            double th = r.Records[0].Values["thetaDeg"] * Math.PI / 180;
            var bbo = CrystalLibrary.Get("BBO"); double w2 = 2 * 2 * Math.PI * C / lam;
            double no = CrystalModel.Idx(bbo.Nx, w2), ne = CrystalModel.Idx(bbo.Nz, w2);
            double inv = Math.Cos(th) * Math.Cos(th) / (no * no) + Math.Sin(th) * Math.Sin(th) / (ne * ne), neTheta2 = 1 / inv;
            double tanRho = 0.5 * neTheta2 * (1 / (ne * ne) - 1 / (no * no)) * Math.Sin(2 * th);
            var prof = r.Output.Profile; var b = prof.Basis; int f = prof.MainSample, nf = prof.Omega.Length;
            double s0 = 0, s1 = 0;
            for (int m = 0; m < b.M; m++) { var p = prof.Data[m * nf + f]; double a = b.Weights[m] * (p.Real * p.Real + p.Imaginary * p.Imaginary); s0 += a; s1 += a * b.X[m]; }
            double cx = s1 / s0, expected = 0.5 * L * Math.Abs(tanRho);
            Console.WriteLine($"    theta {th * 180 / Math.PI:F2} deg, n_o {no:F4}, n_e {ne:F4}, rho {Math.Atan(tanRho) * 1e3:F2} mrad, centroid {cx * 1e6:F3} um, (L/2) tan rho {expected * 1e6:F3} um");
            Assert.Close(expected, Math.Abs(cx), 0.01, 0, "centroid displacement of the second harmonic");
        }
    }
}
