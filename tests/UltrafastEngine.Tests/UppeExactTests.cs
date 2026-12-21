// UppeExactTests.cs -- the exact (non-paraxial) free-space operator and the UPPE coupling of the transverse solver (transverse.equation "uppe"):
// vacuum Gaussian beams against an independent angular-spectrum quadrature, paraxial against exact at high NA, the exact nonlinear prefactor
// k / k_z on plane waves at 0, 30 and 60 degrees, the evanescent share, and the large-angle warning of the envelope equation.
//
// U0 (what the code does today, read before these tests were written):
//  * Spec.Paraxial is false unless transverse.paraxial is set (TransverseProfile.cs, GetBool("paraxial", false); schema default "false"), so the
//    linear operator of every spatial element is the exact one: SpatialEnvelopeProblem.BuildLinearRate gives i (k_z - k) with k_z = sqrt(k^2 - k_perp^2)
//    (k = n omega / c per frequency bin), and -sqrt(k_perp^2 - k^2) - i k for an evanescent mode (it decays); the stored-profile propagation of a linear
//    element (SpatialBulkElement.ExecuteLinear) uses the same expression.
//  * The grid holds k_perp up to j_M / R (radial, quasi-discrete Hankel) or pi / dx (cartesian). A beam of waist w0 has its amplitude spectrum
//    exp(-k_perp^2 w0^2 / 4): at NA 0.3-0.5 (w0 = 0.6 - 1.0 lambda) the grid must reach k_perp = 2 k to hold 1e-9 of it; the user chooses the points.
//  * At NA 0.3-0.5 the exact operator is right for the linear part; what the paraxial envelope model gets wrong is the nonlinear coupling
//    (factor k / k_z, up to 1.15 at 0.5) and the longitudinal field, which is not modelled (the "uppe" option has the first, not the second).
//  * Before this work the "uppe" factor was clamped at 10 (above 84.3 degrees) and was exact below; the clamp is gone, nothing below changes.
//
// Equations used (E = Re{A exp(-i omega t)}; A is the envelope on the carrier, so the engine propagates exp(i (k_z - k) z)).
//  U1  Gaussian E(r, 0) = exp(-r^2 / w0^2) has the Hankel spectrum C(q) = (w0^2 / 2) exp(-q^2 w0^2 / 4) (q = k_perp), and
//      E(r, z) = int_0^inf C(q) exp(i (k_z(q) - k) z) J0(q r) q dq, k_z = sqrt(k^2 - q^2) (evanescent: i sqrt(q^2 - k^2)). The test integrates it by
//      Simpson's rule at 8001 nodes with J0 from the trapezoid rule of its integral representation (exponentially convergent), in double precision.
//      Paraxial limit: E = (1 + i zeta)^-1 exp(-r^2 / (w0^2 (1 + i zeta))), zeta = z / z_R, z_R = k w0^2 / 2: |E(0)| = 1 / sqrt(1 + zeta^2), phase -atan(zeta) (Gouy).
//  U2  k_z - k = -q^2 / 2k - q^4 / 8k^3 - ...: the paraxial operator drops the q^4 term, a phase error -q^4 z / (8 k^3). To first order the field on the
//      axis changes by dE/E = -i (z / 8 k^3) <q^4>, <q^4> = int q^5 exp(-a q^2) dq / int q exp(-a q^2) dq = 2 / a^2 with a = (w0^2 / 4)(1 + i zeta) (the
//      paraxial on-axis field is 1 / (2a)). With z = zeta z_R = zeta k w0^2 / 2: |dE/E| = 2 zeta / ((1 + zeta^2) (k w0)^2) = zeta / (2 (1 + zeta^2)) (lambda / pi w0)^2.
//  U3  A plane wave A exp(i (k_x x + k_z z)) has k_z = k cos(theta). The forward UPPE drives it with i mu0 omega^2 P / (2 k_z); the Kerr polarisation
//      P = 2 eps0 n n2 I E (I = |A|^2, the index change n2 I) gives i (omega / c) n2 I (n omega / (c k_z)) A = i k0 n2 I A / cos(theta) (k0 = omega / c, n = 1
//      in these tests). The intensity of a plane wave does not change along z, so the phase after a length L is k0 n2 I L / cos(theta) beyond the linear one.
//  U5  The intensity spectrum of exp(-r^2 / w0^2) is q exp(-q^2 w0^2 / 2): the share above q = k is exp(-k^2 w0^2 / 2). On a grid of modes the share is a
//      sum with a jump at the cut; with the cut midway between two modes it is the midpoint rule (error proportional to the square of the mode spacing,
//      1 / R^2), and the Richardson combination of two radii removes that error.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Materials;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Pulses;
using UltrafastEngine.Serialization;
using UltrafastEngine.Transverse;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Exact UPPE (non-paraxial free-space propagation)")]
    public class UppeExactTests
    {
        private const double Lam = 1.0e-6, C = 299792458.0;
        private const int Bins = 16;

        private static FrequencyGrid Grid() => FrequencyGrid.Create(Bins, 10e-15, U.W(Lam));
        /// <summary>The bin the single-frequency states use: the one at the report frequency.</summary>
        private static int Bin(FrequencyGrid g) { int b = 0; for (int i = 1; i < g.N; i++) if (Math.Abs(g.OmegaAbsolute[i] - g.ReportOmega) < Math.Abs(g.OmegaAbsolute[b] - g.ReportOmega)) b = i; return b; }

        // ------------------------------------------------------------------ the independent reference: angular-spectrum quadrature
        /// <summary>J0 by the trapezoid rule of (1 / 2 pi) int cos(x sin phi) dphi over a full period (exponentially convergent for 256 nodes up to x ~ 200).</summary>
        private static double J0(double x)
        {
            const int n = 256; double s = 0;
            for (int j = 0; j < n; j++) s += Math.Cos(x * Math.Sin(2 * Math.PI * (j + 0.5) / n));
            return s / n;
        }

        /// <summary>E(r, z) exp(-i k z) of the Gaussian exp(-r^2 / w0^2) by the exact angular spectrum (Simpson, 8001 nodes to exp(-27.6) of the spectrum).</summary>
        private static Complex[] Quadrature(double w0, double k, double z, double[] r)
        {
            const int nq = 8001; double qmax = 2 * Math.Sqrt(27.6) / w0, h = qmax / (nq - 1);
            var spec = new Complex[nq]; var wq = new double[nq];
            for (int a = 0; a < nq; a++)
            {
                double q = a * h, kz2 = k * k - q * q;
                Complex kz = kz2 >= 0 ? Math.Sqrt(kz2) : new Complex(0, Math.Sqrt(-kz2));
                wq[a] = (a == 0 || a == nq - 1) ? 1 : (a % 2 == 1 ? 4 : 2);
                spec[a] = 0.5 * w0 * w0 * Math.Exp(-q * q * w0 * w0 / 4) * Complex.Exp(Complex.ImaginaryOne * (kz - k) * z) * q * wq[a] * h / 3;
            }
            var res = new Complex[r.Length];
            for (int i = 0; i < r.Length; i++) { Complex s = 0; for (int a = 0; a < nq; a++) s += spec[a] * J0(a * h * r[i]); res[i] = s; }
            return res;
        }

        // ------------------------------------------------------------------ the engine side: one frequency bin, linear problem, one exact step
        private sealed class Beam
        {
            public RadialBasis Basis; public int Bin; public double K; public FrequencyGrid Grid;
        }

        /// <summary>A radial grid for a beam of waist w0 up to z = zMax: R = 5 w(zMax) but at least <paramref name="minRadiusLambda"/> (a waist near lambda sends 5e-5 of its amplitude
        /// into waves up to 90 degrees, which a smaller domain wraps back into the beam: at w0 = lambda the field differs from the infinite-space quadrature by
        /// 5.5e-6 at R = 40 lambda, 1.9e-6 at 80 and 6.5e-7 at 160; at w0 = 2 lambda and more, 40 lambda is enough), modes up to 2.2 x the spectrum's reach 10.5 / w0.</summary>
        private static Beam MakeBeam(double w0, double zMax, double minRadiusLambda = 40)
        {
            var g = Grid(); int b = Bin(g); double k = g.OmegaAbsolute[b] / C;
            double R = Math.Max(5 * w0 * Math.Sqrt(1 + Math.Pow(zMax / (k * w0 * w0 / 2), 2)), minRadiusLambda * Lam);
            int m = Math.Max(96, (int)Math.Ceiling(2.2 * R * 10.5 / (w0 * Math.PI)));
            return new Beam { Basis = new RadialBasis(m, R), Bin = b, K = k, Grid = g };
        }

        /// <summary>The field exp(-r^2 / w0^2) propagated z in vacuum, at the grid's radii (the carrier phase exp(i k z) is not in it).</summary>
        private static Complex[] Engine(Beam bm, double w0, double z, bool paraxial)
        {
            var g = bm.Grid; int n = g.N, M = bm.Basis.M;
            var E = new Complex[M * n];
            for (int m = 0; m < M; m++) E[m * n + bm.Bin] = Math.Exp(-bm.Basis.Radius[m] * bm.Basis.Radius[m] / (w0 * w0));
            bm.Basis.ToK(E, n);
            var prob = new SpatialEnvelopeProblem(g, bm.Basis, null, z, new double[n], Enumerable.Repeat(1.0, n).ToArray(), _ => 1.0, paraxial, 0, 0, "t");
            var o = Steppers.Propagate(prob, E, new StepperSettings(), new StepStatistics());
            bm.Basis.ToSpace(o, n);
            var res = new Complex[M]; for (int m = 0; m < M; m++) res[m] = o[m * n + bm.Bin];
            return res;
        }

        /// <summary>Radial points inside 2.5 beam radii at z, thinned to at most 40.</summary>
        private static int[] Points(Beam bm, double w0, double z)
        {
            double zr = bm.K * w0 * w0 / 2, w = w0 * Math.Sqrt(1 + z * z / (zr * zr));
            var idx = Enumerable.Range(0, bm.Basis.M).Where(m => bm.Basis.Radius[m] < 2.5 * w).ToArray();
            int step = Math.Max(1, idx.Length / 40);
            return idx.Where((x, i) => i % step == 0).ToArray();
        }

        [Test(Category = "transverse", Reference = "exact angular spectrum of a Gaussian beam (independent Simpson / trapezoid quadrature in double precision): E(r, z) = int C(q) exp(i (k_z - k) z) J0(q r) q dq", Tolerance = "max |dE| / max |E| < 1e-6 at z = 0.5, 1, 3 z_R for w0 = 2 lambda and 50 lambda; at 50 lambda the paraxial w(z), Gouy phase to 1e-4")]
        public void ExactOperator_VacuumGaussian_EqualsTheAngularSpectrumQuadrature()
        {
            foreach (double w0L in new[] { 2.0, 50.0 })
            {
                double w0 = w0L * Lam; var bm = MakeBeam(w0, 3 * U.W(Lam) / C * w0 * w0 / 2);
                double zr = bm.K * w0 * w0 / 2;
                foreach (double zeta in new[] { 0.5, 1.0, 3.0 })
                {
                    double z = zeta * zr;
                    var e = Engine(bm, w0, z, false); var pts = Points(bm, w0, z);
                    var q = Quadrature(w0, bm.K, z, pts.Select(m => bm.Basis.Radius[m]).ToArray());
                    double mx = q.Max(c => c.Magnitude), dev = 0;
                    for (int a = 0; a < pts.Length; a++) dev = Math.Max(dev, (e[pts[a]] - q[a]).Magnitude);
                    Assert.Less(dev / mx, 1e-6, "w0 = " + w0L + " lambda, z = " + zeta + " zR: max|dE|/max|E| = " + (dev / mx).ToString("G3"));
                    if (w0L == 50.0)
                    {
                        // paraxial analytic beam (1 + i zeta)^-1 exp(-r^2 / (w0^2 (1 + i zeta))): amplitude w0 / w(z) and Gouy phase -atan(zeta)
                        Complex Par(int m) => Complex.Exp(-bm.Basis.Radius[m] * bm.Basis.Radius[m] / (w0 * w0) / new Complex(1, zeta)) / new Complex(1, zeta);
                        double dp = 0;
                        foreach (int m in pts) dp = Math.Max(dp, (e[m] - Par(m)).Magnitude);
                        Assert.Less(dp, 1e-4, "paraxial field at 50 lambda, z = " + zeta + " zR: " + dp.ToString("G3"));
                        // on the innermost grid point (r = 0.04 w0, not the axis) the analytic w0 / w(z) and Gouy phase of the point
                        int m0 = Array.IndexOf(bm.Basis.Radius, bm.Basis.Radius.Min());
                        Assert.Close(Par(m0).Magnitude, e[m0].Magnitude, 1e-4, 0, "amplitude (w0 / w(z) times the Gaussian at the point), zeta " + zeta);
                        Assert.Close(Par(m0).Phase, e[m0].Phase, 0, 1e-4, "Gouy phase plus curvature at the point, zeta " + zeta);
                    }
                }
            }
        }

        [Test(Category = "transverse", Reference = "exact angular spectrum quadrature; first-order estimate |dE/E| = zeta / (2 (1 + zeta^2)) (lambda / pi w0)^2 of the dropped q^4 term (derived in the file header)", Tolerance = "exact equals the quadrature to 1e-6 at w0 = lambda; paraxial minus exact within a factor 1.5 of the estimate at w0 = 1, 2, 4, 8 lambda, and falls by 4 +- 1.5 per doubling of w0 (as w0^-2)")]
        public void ParaxialAndExact_DifferAtHighNa_ByTheFirstCorrection()
        {
            double zeta = 1.0, prevD = double.NaN;
            foreach (double w0L in new[] { 1.0, 2.0, 4.0, 8.0 })
            {
                double w0 = w0L * Lam; var bm = MakeBeam(w0, 1.0 * U.W(Lam) / C * w0 * w0 / 2, 160);
                double z = zeta * bm.K * w0 * w0 / 2;
                var ex = Engine(bm, w0, z, false); var pa = Engine(bm, w0, z, true);
                int m0 = Array.IndexOf(bm.Basis.Radius, bm.Basis.Radius.Min());
                if (w0L == 1.0)
                {
                    var pts = Points(bm, w0, z); var q = Quadrature(w0, bm.K, z, pts.Select(m => bm.Basis.Radius[m]).ToArray());
                    double mx = q.Max(c => c.Magnitude), dev = 0, devPar = 0;
                    for (int a = 0; a < pts.Length; a++) { dev = Math.Max(dev, (ex[pts[a]] - q[a]).Magnitude); devPar = Math.Max(devPar, (pa[pts[a]] - q[a]).Magnitude); }
                    Assert.Less(dev / mx, 1e-6, "exact operator at w0 = lambda equals the quadrature");
                    Assert.Greater(devPar / mx, 1e-3, "the paraxial operator does not (w0 = lambda)");
                }
                double d = (pa[m0] - ex[m0]).Magnitude / ex[m0].Magnitude;
                double est = zeta / (2 * (1 + zeta * zeta)) * Math.Pow(Lam / (Math.PI * w0), 2);
                Assert.True(d > est / 1.5 && d < est * 1.5, "w0 = " + w0L + " lambda: |paraxial - exact| / |exact| on the axis = " + d.ToString("G4") + ", first-order estimate " + est.ToString("G4"));
                if (!double.IsNaN(prevD)) Assert.True(prevD / d > 2.5 && prevD / d < 5.5, "doubling w0 divides the difference by ~4: " + (prevD / d).ToString("G3"));
                prevD = d;
            }
        }

        // ------------------------------------------------------------------ U3: exact nonlinear prefactor on plane waves
        private static (SpatialEnvelopeProblem Prob, CartesianBasis Basis, Complex[] State, int Mode, int Bin, double Kz, double I, FrequencyGrid Grid, NonlinearMedium Med)
            PlaneWave(double thetaDeg, bool uppe, double n2, double lengthM)
        {
            var g = Grid(); int n = g.N, b = Bin(g); double k = g.OmegaAbsolute[b] / C;
            int j = thetaDeg == 0 ? 0 : 40;
            double hw = thetaDeg == 0 ? 20 * Lam : Math.PI * j / (k * Math.Sin(thetaDeg * Math.PI / 180));
            var basis = new CartesianBasis(128, 1, hw, hw);
            var st = new Complex[basis.M * n]; st[j * n + b] = 5e10;   // amplitude sqrt(W / m^2): the field in space is 5e10 / 128 per point; the Kerr phase over 1 um is about 0.01 rad
            var med = new NonlinearMedium { N2 = n2, EnableSelfSteepening = false, EnableRaman = false };
            var prob = new SpatialEnvelopeProblem(g, basis, med, lengthM, new double[n], Enumerable.Repeat(1.0, n).ToArray(), _ => 1.0, false, 0, 0, "t", null, false, null, null, uppe);
            // the local intensity: the field in space and time at one point
            var sp = (Complex[])st.Clone(); basis.ToSpace(sp, n);
            var e = SpectralTransform.FreqToTime(sp.Skip(0).Take(n).ToArray());
            double inten = e.Max(c => c.Real * c.Real + c.Imaginary * c.Imaginary);
            double kz2 = k * k - basis.K2[j];
            return (prob, basis, st, j, b, Math.Sqrt(kz2), inten, g, med);
        }

        [Test(Category = "transverse", Reference = "forward UPPE source i mu0 omega^2 P / (2 k_z) with P = 2 eps0 n n2 I E: Kerr phase rate k0 n2 I / cos(theta) of a plane wave (derived in the file header); theta = 0 is the paraxial envelope value k0 n2 I", Tolerance = "1e-9 relative (rate and propagated phase), theta = 0, 30, 60 degrees")]
        public void ExactNonlinearPrefactor_PlaneWave_IsTheKerrPhaseOverCosTheta()
        {
            const double n2 = 2e-20, L = 1e-6;
            foreach (double th in new[] { 0.0, 30.0, 60.0 })
            {
                var env = PlaneWave(th, false, n2, L); var up = PlaneWave(th, true, n2, L);
                int n = env.Grid.N; double k = env.Grid.OmegaAbsolute[env.Bin] / C, k0 = env.Grid.ReportOmega / C;
                double cos = env.Kz / k;
                if (th > 0) Assert.Close(th, Math.Acos(cos) * 180 / Math.PI, 1e-4, 0, "the mode's angle");
                var r1 = new Complex[env.State.Length]; var r2 = new Complex[env.State.Length];
                env.Prob.Nonlinear(env.State, 0, r1); up.Prob.Nonlinear(up.State, 0, r2);
                int ix = env.Mode * n + env.Bin; var a = env.State[ix];
                Complex expEnv = Complex.ImaginaryOne * k0 * n2 * env.I * a;
                Assert.Close(0, (r1[ix] - expEnv).Magnitude / expEnv.Magnitude, 0, 1e-9, "envelope rate = i k0 n2 I A at " + th + " degrees (it ignores the angle)");
                Complex expUp = expEnv / cos;
                Assert.Close(0, (r2[ix] - expUp).Magnitude / expUp.Magnitude, 0, 1e-9, "UPPE rate = i k0 n2 I A / cos(theta) at " + th + " degrees");
                // the propagated phase: nonlinear against linear run (same problem without the medium), fixed-step RK4IP, I constant along z for a plane wave
                var lin = new SpatialEnvelopeProblem(up.Grid, up.Basis, null, L, new double[n], Enumerable.Repeat(1.0, n).ToArray(), _ => 1.0, false, 0, 0, "t");
                var set = new StepperSettings { Method = "rk4ip", FixedSteps = 20 };
                var oN = Steppers.Propagate(up.Prob, up.State, set, new StepStatistics()); var oL = Steppers.Propagate(lin, up.State, set, new StepStatistics());
                double phase = (oN[ix] / oL[ix]).Phase, expected = k0 * n2 * up.I * L / cos;
                Assert.Close(expected, phase, 1e-9, 0, "Kerr phase after L at " + th + " degrees: " + phase.ToString("G10") + " vs " + expected.ToString("G10"));
                Assert.Close(1, oN[ix].Magnitude / oL[ix].Magnitude, 0, 1e-12, "no amplitude change");
            }
        }

        [Test(Category = "transverse", Reference = "k / k_z = 1 / cos(theta) exactly; the clamp at 10 (above 84.3 degrees) is gone", Tolerance = "1e-14 relative")]
        public void UppeFactor_IsOneOverCosTheta_WithoutClamp_AndZeroForEvanescentModes()
        {
            var g = Grid(); int b = Bin(g); double k = g.OmegaAbsolute[b] / C;
            // cartesian x-line whose modes include sin(theta) = 0.995 (1 / cos = 10.01, which the old clamp cut to 10) and 0.999 (22.4)
            var basis = new CartesianBasis(128, 1, Math.PI * 60 / (0.995 * k), 1);
            var f = SpatialEnvelopeProblem.UppeFactor(g, basis, _ => 1.0);
            double largest = 0; int evan = 0;
            for (int m = 0; m < basis.M; m++)
            {
                double q2 = basis.K2[m], v = f[m * g.N + b];
                if (q2 >= k * k) { Assert.Equal(0.0, v, "evanescent mode " + m); evan++; }
                else { Assert.Close(1 / Math.Sqrt(1 - q2 / (k * k)), v, 1e-14, 0, "mode " + m); largest = Math.Max(largest, v); }
            }
            Assert.Close(1 / Math.Sqrt(1 - 0.995 * 0.995), largest, 1e-12, 0, "the steepest propagating mode (sin 0.995) has 1 / cos = 10.01, not 10");
            Assert.True(evan > 0, "the grid has evanescent modes");
        }

        // ------------------------------------------------------------------ U5: the evanescent share
        private static double EvanescentShare(double w0, int modeEdge)
        {
            var g = Grid(); int b = Bin(g); double k = g.OmegaAbsolute[b] / C;
            var j = Bessel.ZerosJ0(modeEdge + 1);
            double R = 0.5 * (j[modeEdge - 1] + j[modeEdge]) / k;   // the cut at k between modes modeEdge - 1 and modeEdge: the midpoint rule of the mode spacing
            int M = (int)Math.Ceiling(R * 7.5 / w0 / Math.PI);   // modes up to q w0 = 7.5 (spectrum exp(-28))
            M = Math.Max(M, modeEdge + 8);
            var basis = new RadialBasis(M, R);
            var st = new Complex[M * g.N];
            for (int m = 0; m < M; m++) st[m * g.N + b] = Math.Exp(-basis.Radius[m] * basis.Radius[m] / (w0 * w0));
            basis.ToK(st, g.N);
            return SpatialEnvelopeProblem.AngularSpectrum(g, basis, _ => 1.0, st, 1).Evanescent;
        }

        [Test(Category = "transverse", Reference = "Gaussian beam exp(-r^2 / w0^2): the energy share above q = k is exp(-k^2 w0^2 / 2) (intensity spectrum q exp(-q^2 w0^2 / 2)); w0 = 0.4 lambda: 4.25 %", Tolerance = "1e-6 relative after Richardson extrapolation of the 1 / R^2 error of the mode sum at two radii (the cut between two modes)")]
        public void EvanescentShare_OfASubWavelengthGaussian_EqualsTheAnalyticSpectralFraction()
        {
            double w0 = 0.4 * Lam, k = Grid().OmegaAbsolute[Bin(Grid())] / C;
            double analytic = Math.Exp(-k * k * w0 * w0 / 2);
            int ma = 110, mb = 220;
            double sa = EvanescentShare(w0, ma), sb = EvanescentShare(w0, mb);
            var j = Bessel.ZerosJ0(mb + 1);
            double ra = 0.5 * (j[ma - 1] + j[ma]), rb = 0.5 * (j[mb - 1] + j[mb]), rho2 = (rb / ra) * (rb / ra);
            double ext = (rho2 * sb - sa) / (rho2 - 1);
            Assert.True(Math.Abs(sa / analytic - 1) > 1e-6, "(the single-radius sum is not yet at 1e-6: " + (sa / analytic - 1).ToString("G3") + ")");
            Assert.Close(analytic, ext, 1e-6, 0, "evanescent share " + ext.ToString("G8") + " (R-a " + sa.ToString("G8") + ", R-b " + sb.ToString("G8") + ") vs exp(-k^2 w0^2 / 2) = " + analytic.ToString("G8"));
        }

        // ------------------------------------------------------------------ the warnings of a nonlinear element on the engine
        private static UltrafastEngine.Results.RunResult TightBeamPlate(string equation)
        {
            var tv = O("model", "radial", "points", 96, "radiusM", 3e-6);
            if (equation != null) tv.Set("equation", equation);
            var sys = Sys(O("id", "plate", "type", "bulk", "material", "FusedSilica", "lengthM", 2e-6, "beam", O("kind", "gaussian", "w0M", 0.4e-6), "transverse", tv));
            return Go(sys, Spec(O("shape", "gaussian", "centerWavelengthM", 1030e-9, "durationFwhmS", 100e-15, "energyJ", 1e-11, "polarization", "x"), O("physics", O("selfSteepening", false, "raman", false))));
        }

        [Test(Category = "transverse", Reference = "k_perp > n omega / c carries no power; paraxial envelope coupling wrong by 1 / cos(0.3 rad) - 1 = 4.7 %", Tolerance = "warning text and recorded fractions")]
        public void TightBeam_OnTheEnvelopeEquation_WarnsAndNamesUppe_AndUppeDoesNotWarnAboutAngle()
        {
            var env = TightBeamPlate(null); var up = TightBeamPlate("uppe");
            string w = string.Join(" | ", env.Warnings);
            Assert.True(w.Contains("transverse.equation") && w.Contains("uppe") && w.Contains("0.3 rad"), "envelope run warns about the large angle and names the fix: " + w);
            Assert.False(string.Join(" | ", up.Warnings).Contains("paraxial envelope coupling"), "UPPE run has no large-angle warning: " + string.Join(" | ", up.Warnings));
            Assert.True(string.Join(" | ", up.Warnings).Contains("evanescent"), "the evanescent share of a 0.4 um waist in glass is above the limit: " + string.Join(" | ", up.Warnings));
            Assert.Greater(env.Records[0].Values["largeAngleEnergyFraction"], 0.01, "recorded steep share");
            Assert.Greater(up.Records[0].Values["evanescentEnergyFraction"], 1e-3, "recorded evanescent share");
            // a wide beam: no warning, shares near zero
            var tv = O("model", "radial", "points", 64, "radiusM", 0.3e-3);
            var calm = Go(Sys(O("id", "plate", "type", "bulk", "material", "FusedSilica", "lengthM", 1e-3, "beam", O("kind", "gaussian", "w0M", 80e-6), "transverse", tv)),
                Spec(O("shape", "gaussian", "centerWavelengthM", 1030e-9, "durationFwhmS", 100e-15, "energyJ", 1e-9, "polarization", "x")));
            Assert.False(string.Join(" | ", calm.Warnings).Contains("evanescent") || string.Join(" | ", calm.Warnings).Contains("0.3 rad"), "no angle warning for a collimated beam");
            Assert.Less(calm.Records[0].Values["largeAngleEnergyFraction"], 1e-12, "steep share of a 80 um waist");
        }

        // ================================================================== U4: Kerr phase of a focused beam against a first-order (Born) reference
        // Reference (independent of the engine's stepping and grid), E = E0 + E1 with E1 first order in n2, waist at z = L / 2 in a medium of length L:
        //   E0(r, z) = int_0^k C(q) exp(i (k_z - k)(z - L/2)) J0(q r) q dq,  C(q) = (w0^2 / 2) exp(-q^2 w0^2 / 4)   (the cut at q = k is the input beam)
        //   S(r, z)  = i k0 n2 I0 |e0|^2 e0   (e0 = E0 for a0 = 1; k0 n2 I0 is the Kerr rate of the peak amplitude)
        //   E1(r_e, L) = int_0^L dz' int_0^inf g(q) exp(i (k_z - k)(L - z')) S~(q, z') J0(q r_e) q dq,   S~(q, z) = int S(r, z) J0(q r) r dr
        // g = k / k_z for q < k and 0 above (equation "uppe"), g = 1 for all q with the evanescent waves decaying as exp(-(sqrt(q^2 - k^2) + i k)(L - z')) ("envelope").
        // q = k sin(theta) removes the 1 / k_z singularity of g exactly (q dq k / k_z = k^2 sin(theta) dtheta); above k, q = k cosh(u).
        // Paraxial closed form (zeta = (z - L / 2) / z_R, zeta_L = L / (2 z_R), B = k0 n2 I0 z_R): the source |E0|^2 E0 is a Gaussian with q-parameter
        // rho = w0^2 (1 + zeta^2) / (3 - i zeta), propagated on the axis by rho / (rho + i w0^2 (zeta_L - zeta)):
        //   E1(0, L) / E0(0, L) = i B (1 + i zeta_L) int_{-zeta_L}^{zeta_L} dzeta / [ (1 + i zeta) ((1 + 3 i zeta_L) + (zeta_L - 3 i) zeta) ];  zeta_L -> 0 gives i B L / z_R = i k0 n2 I0 L.
        // Thin slab at the focus (L << z_R, on the axis): f = k / k_z = 1 + q^2 / (2 k^2) + ..., the source is S ~ exp(-3 r^2 / w0^2), so FT^-1[q^2 S~](0) = -lap S(0) = (12 / w0^2) S(0)
        // and (E1_uppe - E1_env) / E1_env = 6 / (k w0)^2 = 1.5 theta0^2 (theta0 = 2 / (k w0) is the 1 / e^2 far-field half-angle in the medium).
        private const double KerrN2 = 2e-20;

        private static double BinScale(FrequencyGrid g, int b)
        {
            var u = new Complex[g.N]; u[b] = 1; var t = SpectralTransform.FreqToTime(u); return t[0].Real * t[0].Real + t[0].Imaginary * t[0].Imaginary;
        }

        private static void GaussLegendre(int n, out double[] x, out double[] w)
        {
            x = new double[n]; w = new double[n];
            for (int i = 0; i < n; i++)
            {
                double z = Math.Cos(Math.PI * (i + 0.75) / (n + 0.5)), pp = 0;
                for (int it = 0; it < 100; it++)
                {
                    double p1 = 1, p2 = 0;
                    for (int j = 0; j < n; j++) { double p3 = p2; p2 = p1; p1 = ((2 * j + 1) * z * p2 - j * p3) / (j + 1); }
                    pp = n * (z * p1 - p2) / (z * z - 1);
                    double z1 = z; z = z1 - p1 / pp; if (Math.Abs(z - z1) < 1e-15) break;
                }
                x[i] = z; w[i] = 2 / ((1 - z * z) * pp * pp);
            }
        }

        /// <summary>Composite Gauss-Legendre nodes on [a, b] in <paramref name="panels"/> panels of <paramref name="per"/> nodes.</summary>
        private static void Composite(double a, double b, int panels, int per, List<double> xs, List<double> ws)
        {
            GaussLegendre(per, out var gx, out var gw); double h = (b - a) / panels;
            for (int p = 0; p < panels; p++) for (int j = 0; j < per; j++) { xs.Add(a + (p + 0.5 + 0.5 * gx[j]) * h); ws.Add(0.5 * h * gw[j]); }
        }

        /// <summary>The first-order Kerr field of the reference above at radius rEval (E1 for a0 = 1, with the Kerr rate rate0 = k0 n2 I0 of the peak), both equations, and E0(rEval, L).
        /// <paramref name="scale"/> 1 or 1.5 scales the node counts.</summary>
        private static (Complex E1Uppe, Complex E1Env, Complex E0L) KerrReference(double w0, double k, double rate0, double L, double rEval, double scale)
        {
            double theta0 = 2 / (k * w0), qmax = 16 / w0;
            double thMax = qmax < k ? Math.Asin(qmax / k) : Math.PI / 2;
            var qs = new List<double>(); var fw = new List<double>(); var bu = new List<double>(); var be = new List<double>(); var kzr = new List<double>(); var dec = new List<double>();
            {
                var th = new List<double>(); var tw = new List<double>();
                Composite(0, thMax, Math.Max(8, (int)Math.Ceiling(scale * thMax / (0.5 * theta0))), (int)Math.Round(16 * scale), th, tw);
                for (int a = 0; a < th.Count; a++)
                {
                    double s = Math.Sin(th[a]), c = Math.Cos(th[a]);
                    qs.Add(k * s); kzr.Add(k * c); dec.Add(0);
                    fw.Add(k * k * s * c * tw[a]); bu.Add(k * k * s * tw[a]); be.Add(k * k * s * c * tw[a]);
                }
            }
            if (qmax > k)
            {
                var us = new List<double>(); var uw = new List<double>(); double umax = Math.Log(qmax / k + Math.Sqrt(Math.Pow(qmax / k, 2) - 1));
                Composite(0, umax, (int)Math.Ceiling(8 * scale), (int)Math.Round(16 * scale), us, uw);
                for (int a = 0; a < us.Count; a++)
                {
                    double ch = Math.Cosh(us[a]), sh = Math.Sinh(us[a]);
                    qs.Add(k * ch); kzr.Add(0); dec.Add(k * sh);
                    fw.Add(0); bu.Add(0); be.Add(k * k * ch * sh * uw[a]);
                }
            }
            var rr = new List<double>(); var rw = new List<double>();
            Composite(0, 6 * w0, (int)Math.Ceiling(24 * scale), (int)Math.Round(16 * scale), rr, rw);
            var zz = new List<double>(); var zw = new List<double>();
            Composite(0, L, 1, (int)Math.Round(32 * scale), zz, zw);
            int nq = qs.Count, nr = rr.Count, nz = zz.Count;
            var j0 = new double[nq, nr]; var j0e = new double[nq];
            for (int a = 0; a < nq; a++) { for (int b = 0; b < nr; b++) j0[a, b] = J0(qs[a] * rr[b]); j0e[a] = J0(qs[a] * rEval); }
            Complex I = Complex.ImaginaryOne, e1u = 0, e1e = 0, e0L = 0;
            var c0 = new double[nq]; for (int a = 0; a < nq; a++) c0[a] = 0.5 * w0 * w0 * Math.Exp(-qs[a] * qs[a] * w0 * w0 / 4);
            for (int c = 0; c < nz; c++)
            {
                var e0 = new Complex[nr];
                for (int a = 0; a < nq; a++)
                {
                    if (fw[a] == 0) continue;
                    var ph = Complex.Exp(I * (kzr[a] - k) * (zz[c] - L / 2)) * (fw[a] * c0[a]);
                    for (int b = 0; b < nr; b++) e0[b] += ph * j0[a, b];
                }
                var src = new Complex[nr];
                for (int b = 0; b < nr; b++) src[b] = I * rate0 * (e0[b].Real * e0[b].Real + e0[b].Imaginary * e0[b].Imaginary) * e0[b] * (rr[b] * rw[b]);
                double d = L - zz[c];
                for (int a = 0; a < nq; a++)
                {
                    Complex st = 0; for (int b = 0; b < nr; b++) st += src[b] * j0[a, b];
                    Complex prop = kzr[a] > 0 ? Complex.Exp(I * (kzr[a] - k) * d) : Complex.Exp(-dec[a] * d - I * k * d);
                    e1u += zw[c] * bu[a] * prop * st * j0e[a];
                    e1e += zw[c] * be[a] * prop * st * j0e[a];
                }
            }
            // E0(rEval, L) and the full-forward check value
            for (int a = 0; a < nq; a++) if (fw[a] != 0) e0L += fw[a] * c0[a] * Complex.Exp(I * (kzr[a] - k) * L / 2) * j0e[a];
            return (e1u, e1e, e0L);
        }

        /// <summary>The paraxial closed form of E1(0, L) / E0(0, L) (see the header): B = k0 n2 I0 z_R, zeta_L = L / (2 z_R).</summary>
        private static Complex ParaxialBornRatio(double bKerr, double zetaL)
        {
            Complex I = Complex.ImaginaryOne; GaussLegendre(64, out var x, out var w); Complex s = 0;
            for (int j = 0; j < x.Length; j++)
            {
                double zt = zetaL * x[j];
                s += w[j] * zetaL / ((1 + I * zt) * ((1 + 3 * I * zetaL) + (zetaL - 3 * I) * zt));
            }
            return I * bKerr * (1 + I * zetaL) * s;
        }

        /// <summary>The engine run: the waist Gaussian, back-propagated to the entrance (evanescent modes zero), through a Kerr medium of length L (2 z_R by default); E1 = (E_nl - E_lin) / a0 at the innermost radius.</summary>
        private static (Complex E1, double R0, double Share) KerrEngine(double w0, double nIdx, double R, int M, bool uppe, int steps, double kerrB, double lengthOverZr = 2.0)
        {
            var g = Grid(); int n = g.N, b = Bin(g); double k = nIdx * g.OmegaAbsolute[b] / C, k0 = g.ReportOmega / C;
            double zr = k * w0 * w0 / 2, L = lengthOverZr * zr;
            double i0 = kerrB / (k0 * KerrN2 * zr), a0 = Math.Sqrt(i0 / BinScale(g, b));
            var basis = new RadialBasis(M, R); var st = new Complex[M * n];
            for (int m = 0; m < M; m++) st[m * n + b] = a0 * Math.Exp(-basis.Radius[m] * basis.Radius[m] / (w0 * w0));
            basis.ToK(st, n);
            for (int m = 0; m < M; m++)
            {
                double kz2 = k * k - basis.K2[m];
                st[m * n + b] = kz2 > 0 ? st[m * n + b] * Complex.Exp(-Complex.ImaginaryOne * (Math.Sqrt(kz2) - k) * L / 2) : Complex.Zero;
            }
            var med = new NonlinearMedium { N2 = KerrN2, EnableSelfSteepening = false, EnableRaman = false };
            var ones = Enumerable.Repeat(1.0, n).ToArray(); var zeros = new double[n];
            var nl = new SpatialEnvelopeProblem(g, basis, med, L, zeros, ones, _ => nIdx, false, 0, 0, "t", null, false, null, null, uppe);
            var lin = new SpatialEnvelopeProblem(g, basis, null, L, zeros, ones, _ => nIdx, false, 0, 0, "t");
            var set = new StepperSettings { Method = "rk4ip", FixedSteps = steps };
            var oN = Steppers.Propagate(nl, st, set, new StepStatistics()); var oL = Steppers.Propagate(lin, st, set, new StepStatistics());
            basis.ToSpace(oN, n); basis.ToSpace(oL, n);
            int m0 = Array.IndexOf(basis.Radius, basis.Radius.Min());
            return ((oN[m0 * n + b] - oL[m0 * n + b]) / a0, basis.Radius[m0], 0);
        }

        /// <summary>A radius R near <paramref name="r0Lambda"/> wavelengths with k midway between the modes j_c / R and j_{c+1} / R, and the number of modes up to q = 16 / w0.</summary>
        private static (double R, int M) MidwayGrid(double k, double r0M, double w0)
        {
            int c = (int)Math.Round(k * r0M / Math.PI); var j = Bessel.ZerosJ0(c + 2);
            double R = 0.5 * (j[c - 1] + j[c]) / k;
            return (R, Math.Max(c + 8, (int)Math.Ceiling(16 / w0 * R / Math.PI)));
        }

        [Test(Category = "transverse", Reference = "first-order (Born) Kerr field of a focused Gaussian beam; paraxial closed form E1 / E0 = i B (1 + i zeta_L) int dzeta / [(1 + i zeta)((1 + 3 i zeta_L) + (zeta_L - 3 i) zeta)] (derived in the header, limit zeta_L -> 0 is i k0 n2 I0 L)", Tolerance = "reference vs closed form 1e-5; engine (uppe and envelope) vs the reference at the innermost radius 1e-4, w0 = 100 lambda, L = 2 z_R")]
        public void KerrPhase_LowNa_MatchesTheParaxialBornIntegral()
        {
            var g = Grid(); int b = Bin(g); double k = g.OmegaAbsolute[b] / C, w0 = 100 * Lam, zr = k * w0 * w0 / 2, L = 2 * zr, bK = 1e-5;
            Assert.Close(1e-5 * 2e-3, ParaxialBornRatio(1e-5, 1e-3).Imaginary, 1e-3, 0, "closed form, thin-slab limit i B L / z_R");
            var tight = KerrReference(w0, k, bK / zr, L, 0, 1.0); var chk = KerrReference(w0, k, bK / zr, L, 0, 1.5);
            Assert.Close(0, (tight.E1Uppe - chk.E1Uppe).Magnitude / tight.E1Uppe.Magnitude, 0, 1e-6, "reference converged (1.5 x nodes)");
            var cf = ParaxialBornRatio(bK, L / (2 * zr)); var rat = tight.E1Uppe / tight.E0L;
            Assert.Close(0, (rat - cf).Magnitude / cf.Magnitude, 0, 1e-5, "reference E1 / E0 on the axis " + rat + " vs closed form " + cf);
            double R = 5 * w0 * Math.Sqrt(1 + 4); int M = Math.Max(96, (int)Math.Ceiling(2.2 * R * 10.5 / (w0 * Math.PI)));
            foreach (bool up in new[] { true, false })
            {
                var eng = KerrEngine(w0, 1.0, R, M, up, 100, bK); var eng4 = KerrEngine(w0, 1.0, R, M, up, 400, bK);
                Assert.Less((eng.E1 - eng4.E1).Magnitude / eng.E1.Magnitude, 1e-6, "stepping converged (100 vs 400 steps), uppe " + up);
                var rf = KerrReference(w0, k, bK / zr, L, eng.R0, 1.0); var want = up ? rf.E1Uppe : rf.E1Env;
                double dev = (eng.E1 - want).Magnitude / want.Magnitude;
                Console.WriteLine("  [U4 low NA, uppe " + up + "] engine vs reference " + dev.ToString("G3") + "; reference vs closed form " + ((rat - cf).Magnitude / cf.Magnitude).ToString("G3"));
                Assert.Less(dev, 1e-4, "w0 = 100 lambda, uppe " + up + ": engine E1 " + eng.E1 + " vs reference " + want + " (relative " + dev.ToString("G3") + ")");
            }
        }

        [Test(Category = "transverse", Reference = "first-order (Born) Kerr field of a focused Gaussian beam by the exact angular spectrum (header): equation uppe has g = k / k_z, equation envelope g = 1; independent of the engine's grid and stepping", Tolerance = "engine vs reference 1e-3 relative at theta0 = 0.2 and 0.3 (n = 1) and 0.3 (n = 1.45), R about 40 lambda, L = 2 z_R; stepping converged to 1e-6 first", Slow = true)]
        public void KerrPhase_HighNa_UppeMatchesTheExactBornReference()
        {
            var g = Grid(); int b = Bin(g); double bK = 1e-5;
            foreach (var (th0, nIdx) in new[] { (0.2, 1.0), (0.3, 1.0), (0.3, 1.45) })
            {
                double k = nIdx * g.OmegaAbsolute[b] / C, w0 = 2 / (k * th0), zr = k * w0 * w0 / 2, L = 2 * zr;
                var (R, M) = MidwayGrid(k, 40 * Lam, w0);
                var r1 = KerrReference(w0, k, bK / zr, L, 0, 1.0);   // placeholder for the node check below
                var chk = KerrReference(w0, k, bK / zr, L, 0, 1.5);
                Assert.Close(0, (r1.E1Uppe - chk.E1Uppe).Magnitude / r1.E1Uppe.Magnitude, 0, 1e-6, "reference converged, theta0 " + th0);
                foreach (bool up in new[] { true, false })
                {
                    var eng = KerrEngine(w0, nIdx, R, M, up, 100, bK); var eng4 = KerrEngine(w0, nIdx, R, M, up, 400, bK);
                    Assert.Less((eng.E1 - eng4.E1).Magnitude / eng.E1.Magnitude, 1e-6, "stepping converged, theta0 " + th0);
                    var rf = KerrReference(w0, k, bK / zr, L, eng.R0, 1.0); var want = up ? rf.E1Uppe : rf.E1Env;
                    double dev = (eng.E1 - want).Magnitude / want.Magnitude;
                    Console.WriteLine("  [U4 high NA, theta0 " + th0 + ", n " + nIdx + ", uppe " + up + "] engine vs reference " + dev.ToString("G3") + "; uppe / envelope E1 ratio " + (rf.E1Uppe / rf.E1Env).Real.ToString("G5"));
                    Assert.Less(dev, 1e-3, "theta0 " + th0 + ", n " + nIdx + ", uppe " + up + ": engine E1 " + eng.E1 + " vs reference " + want + " (relative " + dev.ToString("G3") + ")");
                }
            }
        }

        [Test(Category = "transverse", Reference = "first-order Born reference (header) at theta0 = 0.45; the singular k / k_z sampled midway between modes converges as R^-1/2 (unverified law: the test checks it)", Tolerance = "successive differences E(80) - E(40), E(160) - E(80) fall by sqrt 2 +- 25 %; Richardson 2 E(160) - E(40) equals the reference to 1e-3", Slow = true)]
        public void KerrPhase_Theta045_ConvergesWithTheGridRadius()
        {
            var g = Grid(); int b = Bin(g); double bK = 1e-5, k = g.OmegaAbsolute[b] / C, w0 = 2 / (k * 0.45), zr = k * w0 * w0 / 2, L = 2 * zr;
            var e = new Complex[3]; double r0 = 0; int idx = 0;
            foreach (double rl in new[] { 40.0, 80.0, 160.0 })
            {
                var (R, M) = MidwayGrid(k, rl * Lam, w0);
                var eng = KerrEngine(w0, 1.0, R, M, true, 100, bK); e[idx++] = eng.E1; r0 = eng.R0;
            }
            var rf = KerrReference(w0, k, bK / zr, L, r0, 1.0).E1Uppe;
            double d1 = (e[1] - e[0]).Magnitude, d2 = (e[2] - e[1]).Magnitude, ratio = d1 / d2;
            var rich = 2 * e[2] - e[0];
            string msg = "E(40), E(80), E(160) = " + e[0] + ", " + e[1] + ", " + e[2] + "; differences " + d1.ToString("G3") + ", " + d2.ToString("G3") + " (ratio " + ratio.ToString("G3") + "); reference at r0 (" + r0.ToString("G3") + " m): " + rf + "; Richardson " + rich;
            Console.WriteLine("  [U4 theta0 0.45] " + msg);
            Assert.True(ratio > Math.Sqrt(2) * 0.75 && ratio < Math.Sqrt(2) * 1.25, "R^-1/2 convergence: " + msg);
            Assert.Less((rich - rf).Magnitude / rf.Magnitude, 1e-3, "Richardson vs reference: " + msg);
        }

        [Test(Category = "transverse", Reference = "thin slab at the focus: (E1_uppe - E1_env) / E1_env = 6 / (k w0)^2 = 1.5 theta0^2 on the axis (derived in the header)", Tolerance = "within 10 % at theta0 = 0.05 and 0.1; the ratio of the differences at 0.2 and 0.1 is 4 +- 25 %")]
        public void KerrPhase_ThinSlabAtFocus_UppeExceedsEnvelopeByOneAndAHalfThetaSquared()
        {
            var g = Grid(); int b = Bin(g); double k = g.OmegaAbsolute[b] / C, bK = 1e-4; var del = new Dictionary<double, double>();
            foreach (double th0 in new[] { 0.05, 0.1, 0.2 })
            {
                double w0 = 2 / (k * th0), zr = k * w0 * w0 / 2;
                var (R, M) = MidwayGrid(k, 40 * Lam, w0);
                var up = KerrEngine(w0, 1.0, R, M, true, 2, bK, 0.01); var env = KerrEngine(w0, 1.0, R, M, false, 2, bK, 0.01);
                double d = (up.E1 / env.E1).Real - 1; del[th0] = d; Console.WriteLine("  [U4 thin slab, theta0 " + th0 + "] (E1_uppe - E1_env) / E1_env = " + d.ToString("G5") + " vs 1.5 theta0^2 = " + (1.5 * th0 * th0).ToString("G5"));
                if (th0 < 0.15) Assert.Close(1.5 * th0 * th0, d, 0.10, 0, "theta0 " + th0 + ": (E1_uppe - E1_env) / E1_env = " + d.ToString("G4") + " vs 1.5 theta0^2 = " + (1.5 * th0 * th0).ToString("G4"));
            }
            double rr = del[0.2] / del[0.1];
            Assert.True(rr > 3 && rr < 5, "the difference grows as theta0^2: Delta(0.2) / Delta(0.1) = " + rr.ToString("G3"));
        }

        [Test(Category = "transverse", Reference = "forward UPPE: the conserved z-flux of a lossless Kerr step is sum k_z |E_perp|^2 (d/dz = 2 k Re sum A* N = 0); sum |E_perp|^2 is not", Tolerance = "measured, not gated: relative change of both for a theta0 = 0.4 beam, k0 n2 I0 z_R = 0.1, L = z_R, uppe, radial grid")]
        public void KerrEnergyBooking_AtHighNa_IsMeasured()
        {
            var g = Grid(); int n = g.N, b = Bin(g); double k = g.OmegaAbsolute[b] / C, k0 = g.ReportOmega / C, w0 = 2 / (k * 0.4), zr = k * w0 * w0 / 2;
            var (R, M) = MidwayGrid(k, 40 * Lam, w0); var basis = new RadialBasis(M, R);
            double a0 = Math.Sqrt(0.1 / (k0 * KerrN2 * zr) / BinScale(g, b));
            var st = new Complex[M * n]; for (int m = 0; m < M; m++) st[m * n + b] = a0 * Math.Exp(-basis.Radius[m] * basis.Radius[m] / (w0 * w0));
            basis.ToK(st, n); for (int m = 0; m < M; m++) if (k * k - basis.K2[m] <= 0) st[m * n + b] = 0;
            var med = new NonlinearMedium { N2 = KerrN2, EnableSelfSteepening = false, EnableRaman = false };
            var prob = new SpatialEnvelopeProblem(g, basis, med, zr, new double[n], Enumerable.Repeat(1.0, n).ToArray(), _ => 1.0, false, 0, 0, "t", null, false, null, null, true);
            var o = Steppers.Propagate(prob, st, new StepperSettings { Method = "rk4ip", FixedSteps = 400 }, new StepStatistics());
            double e0 = 0, e1 = 0, f0 = 0, f1 = 0;
            for (int m = 0; m < M; m++)
            {
                double kz = Math.Sqrt(Math.Max(0, k * k - basis.K2[m])), a = st[m * n + b].Magnitude, c = o[m * n + b].Magnitude;
                e0 += a * a; e1 += c * c; f0 += kz * a * a; f1 += kz * c * c;
            }
            Console.WriteLine("  [U4 energy booking, theta0 0.4, B = 0.1] sum|E|^2 changes by " + (e1 / e0 - 1).ToString("G4") + "; sum k_z|E|^2 changes by " + (f1 / f0 - 1).ToString("G4"));
            Assert.Less(Math.Abs(f1 / f0 - 1), 1e-6, "the z-flux sum k_z |E_perp|^2 is the conserved quantity of the lossless uppe Kerr step: " + (f1 / f0 - 1).ToString("G4"));
        }

        private static UltrafastEngine.Results.RunResult FocusedPlate(double energyJ)
        {
            // theta0 = 2 / (k w0) = 0.4 in silica at 1030 nm; L = z_R / 4
            double k = 2 * Math.PI * 1.45 / 1030e-9, w0 = 2 / (k * 0.4), zr = k * w0 * w0 / 2;
            var tv = O("model", "radial", "points", 128, "radiusM", 40 * 1030e-9 / 1.45, "equation", "uppe");
            var sys = Sys(O("id", "plate", "type", "bulk", "material", "FusedSilica", "lengthM", zr / 4, "beam", O("kind", "gaussian", "w0M", w0), "transverse", tv));
            return Go(sys, Spec(O("shape", "gaussian", "centerWavelengthM", 1030e-9, "durationFwhmS", 100e-15, "energyJ", energyJ, "polarization", "x"), O("physics", O("selfSteepening", false, "raman", false))));
        }

        [Test(Category = "transverse", Reference = "forward UPPE: the exact Kerr step conserves sum cos(theta)|E_perp|^2, so the energy sum |E_perp|^2 changes by a convention term of order theta0^2 B (measured at theta0 = 0.4: +1.2e-4 at B = 0.017, 1e-5 at B = 0.09 and -1.5e-3 at B = 0.18 for a waist at the entrance of a z_R / 4 plate; -1.4e-3 at B = 0.1 for a waist at the middle of a z_R plate, single frequency)", Tolerance = "loss budget closes to 1e-9 of the input; the convention term is booked under its own name, is linear in B in the small-B regime (B = 0.005 and 0.010: ratio 2 +- 15 %) and exceeds the solver remainder by 10x")]
        public void UppeFluxConvention_AtHighNa_IsBookedByName_AndTheBudgetCloses()
        {
            var lo = FocusedPlate(0.005e-6); var hi = FocusedPlate(0.01e-6);
            double[] frac = new double[2], num = new double[2]; int i = 0;
            foreach (var r in new[] { lo, hi })
            {
                var rec = r.Records[0];
                Assert.True(rec.LossJ.ContainsKey("uppe flux convention"), "booked by name: " + string.Join(", ", rec.LossJ.Keys));
                double booked = rec.LossJ.Values.Sum();
                Assert.Close(0, (rec.EnergyInJ - rec.EnergyOutJ - booked) / rec.EnergyInJ, 0, 1e-9, "the budget closes");
                frac[i] = rec.LossJ["uppe flux convention"] / rec.EnergyInJ; num[i] = (booked - rec.LossJ["uppe flux convention"]) / rec.EnergyInJ; i++;
                Console.WriteLine("  [uppe flux convention] E " + (i == 1 ? 1 : 2) + " uJ: B " + rec.BIntegralRad.ToString("G3") + ", convention " + frac[i - 1].ToString("G4") + ", remainder " + num[i - 1].ToString("G3"));
            }
            Assert.True(Math.Abs(frac[0]) > 1e-6, "a measurable convention term");
            Assert.Close(2.0, frac[1] / frac[0], 0.15, 0, "linear in B");
            Assert.Greater(Math.Abs(frac[0]), 10 * Math.Abs(num[0]), "the solver remainder is far below the convention term");
        }

        // ================================================================== U6: the longitudinal field in the Kerr term (cartesian grid)
        // E_z = -(k_x E_x + k_y E_y) / k_z per plane wave (Gauss, forward wave). The two stored polarisations are driven by the projection of the full vector Kerr polarisation
        // N_j = i k0 n2 [(2/3)(E.E*) E_j + (1/3)(E.E) E_j*] on the transverse plane of each wave, rate_t = f [N_t - k_t (k_perp.N_perp + k_z N_z) / k^2], f = k / k_z.
        // Plane waves (single mode, k in the x-z plane, theta from the axis; I_perp = |E_x|^2 + |E_y|^2):
        //   TM (E_x only, E = A (1, 0, -tan theta)): E.E* = |A|^2 / cos^2, P || E, so Pi N = N: rate / (i k0 n2 I_perp A) = 1 / cos^3 theta;
        //   TE (E_y only): E_z = 0, rate / (i k0 n2 I_perp A) = 1 / cos theta;
        //   circular E = a (cos theta, i, -sin theta) / sqrt 2: E.E = 0, E.E* = |a|^2, an eigen-polarisation: rate_x / E_x = rate_y / E_y = i (2/3) k0 n2 |a|^2 / cos theta,
        //   |a|^2 = 2 I_perp / (1 + cos^2 theta).
        // Thin slab at the focus (leading order in theta0, on the axis; derived once by hand, checked by the gate below): E_x = a g, g = exp(-r^2 / w0^2), E_z = (i / k) div E_perp.
        //   x-linear: N_z = (1/3) K E_z, the projection removes (8/9)(k_x^2 / k^2) S~: relative change of the on-axis nonlinear phase = -(16/3) / (k w0)^2 = -(4/3) theta0^2;
        //   circular: relative change -4 / (k w0)^2 = -theta0^2.

        private static CartesianBasis Cart(int n, double halfWidth, bool line) => new CartesianBasis(n, line ? 1 : n, halfWidth, halfWidth);

        /// <summary>The vector state [E_x; E_y] (k space, evanescent modes zero) of the space fields given per point.</summary>
        private static Complex[] VectorState(CartesianBasis basis, FrequencyGrid g, int b, double k, Func<int, Complex> ex, Func<int, Complex> ey)
        {
            int n = g.N, M = basis.M; var st = new Complex[2 * M * n]; var x = new Complex[M * n]; var y = new Complex[M * n];
            for (int m = 0; m < M; m++) { x[m * n + b] = ex(m); y[m * n + b] = ey(m); }
            basis.ToK(x, n); basis.ToK(y, n);
            for (int m = 0; m < M; m++) if (k * k - basis.K2[m] <= 0) { x[m * n + b] = 0; y[m * n + b] = 0; }
            Array.Copy(x, 0, st, 0, M * n); Array.Copy(y, 0, st, M * n, M * n); return st;
        }

        private static SpatialEnvelopeProblem VecProblem(FrequencyGrid g, CartesianBasis basis, double length, bool kerr, bool longitudinal, double nIdx = 1.0)
        {
            int n = g.N; var med = kerr ? new NonlinearMedium { N2 = KerrN2, EnableSelfSteepening = false, EnableRaman = false } : null;
            return new SpatialEnvelopeProblem(g, basis, med, length, new double[n], Enumerable.Repeat(1.0, n).ToArray(), _ => nIdx, false, 0, 0, "t", null, true, null, null, true, longitudinal);
        }

        [Test(Category = "transverse", Reference = "full-vector isotropic Kerr N_j = i k0 n2 [(2/3)(E.E*) E_j + (1/3)(E.E) E_j*] projected on the transverse plane of a plane wave: TM 1 / cos^3 theta, TE 1 / cos theta, circular i (2/3) k0 n2 |a|^2 / cos theta (derived in the header)", Tolerance = "1e-9 relative (single plane wave), theta = 0, 30, 60 degrees; theta = 0 equals the longitudinal-off rate to 1e-12")]
        public void Longitudinal_PlaneWaves_TmTeAndCircularRates()
        {
            var g = Grid(); int n = g.N, b = Bin(g); double k = g.OmegaAbsolute[b] / C, k0 = g.ReportOmega / C;
            foreach (double thDeg in new[] { 0.0, 30.0, 60.0 })
            {
                double th = thDeg * Math.PI / 180, cos = Math.Cos(th);
                int j = thDeg == 0 ? 0 : 40; double hw = thDeg == 0 ? 20 * Lam : Math.PI * j / (k * Math.Sin(th));
                var basis = new CartesianBasis(128, 1, hw, hw); int M = basis.M;
                if (thDeg > 0) Assert.Close(thDeg, Math.Acos(Math.Sqrt(1 - basis.K2[j] / (k * k))) * 180 / Math.PI, 1e-4, 0, "the mode's angle");
                var on = VecProblem(g, basis, 1e-6, true, true); var off = VecProblem(g, basis, 1e-6, true, false);
                foreach (string pol in new[] { "TM", "TE", "circular" })
                {
                    var st = new Complex[2 * M * n]; double amp = 5e10;
                    if (pol == "TM") st[j * n + b] = amp;
                    else if (pol == "TE") st[M * n + j * n + b] = amp;
                    else { st[j * n + b] = amp * cos / Math.Sqrt(2); st[M * n + j * n + b] = amp * Complex.ImaginaryOne / Math.Sqrt(2); }
                    // the time-domain intensity of the transverse components at one point (the plane wave has the same magnitude at every point)
                    var sp = (Complex[])st.Clone(); var xs = new Complex[M * n]; var ys = new Complex[M * n]; Array.Copy(sp, 0, xs, 0, M * n); Array.Copy(sp, M * n, ys, 0, M * n);
                    basis.ToSpace(xs, n); basis.ToSpace(ys, n);
                    double ix = Math.Pow(SpectralTransform.FreqToTime(xs.Take(n).ToArray())[0].Magnitude, 2), iy = Math.Pow(SpectralTransform.FreqToTime(ys.Take(n).ToArray())[0].Magnitude, 2), iperp = ix + iy;
                    var rate = new Complex[on.Length]; on.Nonlinear(st, 0, rate);
                    int ix0 = j * n + b, iy0 = M * n + j * n + b;
                    Complex ax = st[ix0], ay = st[iy0];
                    if (pol == "TM") Assert.Close(0, (rate[ix0] / (Complex.ImaginaryOne * k0 * KerrN2 * iperp * ax) - 1 / (cos * cos * cos)).Magnitude * cos * cos * cos, 0, thDeg == 0 ? 1e-12 : 1e-9, "TM " + thDeg + " deg: rate / (i k0 n2 I A) = 1 / cos^3 = " + (1 / (cos * cos * cos)).ToString("G10") + ", got " + (rate[ix0] / (Complex.ImaginaryOne * k0 * KerrN2 * iperp * ax)));
                    else if (pol == "TE") Assert.Close(0, (rate[iy0] / (Complex.ImaginaryOne * k0 * KerrN2 * iperp * ay) - 1 / cos).Magnitude * cos, 0, 1e-9, "TE " + thDeg + " deg: rate / (i k0 n2 I A) = 1 / cos");
                    else
                    {
                        double a2 = 2 * iperp / (1 + cos * cos); Complex want = Complex.ImaginaryOne * 2.0 / 3 * k0 * KerrN2 * a2 / cos;
                        Assert.Close(0, (rate[ix0] / ax - want).Magnitude / want.Magnitude, 0, 1e-9, "circular " + thDeg + " deg: rate_x / E_x = i (2/3) k0 n2 |a|^2 / cos");
                        Assert.Close(0, (rate[iy0] / ay - want).Magnitude / want.Magnitude, 0, 1e-9, "circular " + thDeg + " deg: rate_y / E_y (no rotation: an eigen-polarisation)");
                    }
                    if (thDeg == 0)
                    {
                        var r2 = new Complex[off.Length]; off.Nonlinear(st, 0, r2);
                        double mag = rate.Max(c => c.Magnitude);
                        for (int q = 0; q < rate.Length; q++) if ((rate[q] - r2[q]).Magnitude > 1e-12 * mag) throw new AssertionException(pol + " at 0 degrees: longitudinal on and off differ at " + q + ": " + rate[q] + " vs " + r2[q]);
                    }
                }
            }
        }

        private static (double Q, double Qperp) ZFlux(Complex[] st, CartesianBasis basis, FrequencyGrid g, double k)
        {
            int n = g.N, M = basis.M; double q = 0, qp = 0;
            for (int i = 0; i < n; i++)
            {
                double w = g.OmegaAbsolute[i]; if (!(w > 0)) continue; double ki = w / C;
                for (int m = 0; m < M; m++)
                {
                    double kz2 = ki * ki - basis.K2[m]; if (kz2 <= 0) continue; double kz = Math.Sqrt(kz2);
                    var ex = st[m * n + i]; var ey = st[M * n + m * n + i]; var ez = -(basis.Kx[m] * ex + basis.Ky[m] * ey) / kz;
                    double pp = ex.Real * ex.Real + ex.Imaginary * ex.Imaginary + ey.Real * ey.Real + ey.Imaginary * ey.Imaginary;
                    qp += kz * pp; q += kz * (pp + ez.Real * ez.Real + ez.Imaginary * ez.Imaginary);
                }
            }
            return (q, qp);
        }

        [Test(Category = "transverse", Reference = "forward UPPE with the projected full-vector Kerr term conserves Q = sum k_z (|E_x|^2 + |E_y|^2 + |E_z|^2) exactly (dQ/dz = 2 k Re sum E*.N = 0 for a real n2); sum k_z |E_perp|^2 is not conserved", Tolerance = "relative drift of Q below 1e-8; the drift of sum k_z |E_perp|^2 at least 100 x larger; theta0 = 0.3, k0 n2 I0 z_R = 0.1, L = z_R, rk4ip 400 steps", Slow = true)]
        public void Longitudinal_KerrConserves_TheZFlux()
        {
            var g = Grid(); int n = g.N, b = Bin(g); double k = g.OmegaAbsolute[b] / C, k0 = g.ReportOmega / C, w0 = 2 / (k * 0.3), zr = k * w0 * w0 / 2;
            var basis = Cart(96, 8 * w0, false); double a0 = Math.Sqrt(0.1 / (k0 * KerrN2 * zr) / BinScale(g, b));
            var prob = VecProblem(g, basis, zr, true, true);
            foreach (bool circ in new[] { false, true })
            {
                Func<int, Complex> g0 = m => a0 * Math.Exp(-(basis.X[m] * basis.X[m] + basis.Y[m] * basis.Y[m]) / (w0 * w0));
                var st = circ ? VectorState(basis, g, b, k, m => g0(m) / Math.Sqrt(2), m => Complex.ImaginaryOne * g0(m) / Math.Sqrt(2)) : VectorState(basis, g, b, k, g0, m => 0);
                var o = Steppers.Propagate(prob, st, new StepperSettings { Method = "rk4ip", FixedSteps = 400 }, new StepStatistics());
                var (q0, p0) = ZFlux(st, basis, g, k); var (q1, p1) = ZFlux(o, basis, g, k);
                double dq = Math.Abs(q1 / q0 - 1), dp = Math.Abs(p1 / p0 - 1);
                Console.WriteLine("  [G6.2 " + (circ ? "circular" : "x-linear") + "] drift of Q " + dq.ToString("G3") + ", of sum k_z |E_perp|^2 " + dp.ToString("G3"));
                Assert.Less(dq, 1e-8, (circ ? "circular" : "x-linear") + ": relative drift of Q = sum k_z |E|^2: " + dq.ToString("G3") + " (sum k_z |E_perp|^2 drifts by " + dp.ToString("G3") + ")");
                Assert.Greater(dp, 100 * Math.Max(dq, 1e-15), (circ ? "circular" : "x-linear") + ": the test bites, sum k_z |E_perp|^2 drift " + dp.ToString("G3") + " vs Q drift " + dq.ToString("G3"));
            }
        }

        [Test(Category = "transverse", Reference = "thin slab at the focus (header): the longitudinal field changes the on-axis nonlinear phase of the uppe equation by -(4/3) theta0^2 (x-linear) and -theta0^2 (circular), leading order", Tolerance = "10 % at theta0 = 0.1; ratio of the changes at 0.2 and 0.1 equals 4 +- 25 %; L = 0.01 z_R, cartesian dx <= lambda / 6, half-width 8 w0")]
        public void Longitudinal_ThinSlabAtFocus_OnAxisPhaseChangesByTheta0Squared()
        {
            var g = Grid(); int n = g.N, b = Bin(g); double k = g.OmegaAbsolute[b] / C, k0 = g.ReportOmega / C;
            foreach (bool circ in new[] { false, true })
            {
                var chg = new Dictionary<double, double>();
                foreach (double th0 in new[] { 0.1, 0.2 })
                {
                    double w0 = 2 / (k * th0), zr = k * w0 * w0 / 2, L = 0.01 * zr; int N = 2 * (int)Math.Ceiling(8 * w0 / (Lam / 6));
                    var basis = Cart(N, 8 * w0, false); double a0 = Math.Sqrt(1e-4 / (k0 * KerrN2 * zr) / BinScale(g, b));
                    Func<int, Complex> g0 = m => a0 * Math.Exp(-(basis.X[m] * basis.X[m] + basis.Y[m] * basis.Y[m]) / (w0 * w0));
                    var st = circ ? VectorState(basis, g, b, k, m => g0(m) / Math.Sqrt(2), m => Complex.ImaginaryOne * g0(m) / Math.Sqrt(2)) : VectorState(basis, g, b, k, g0, m => 0);
                    var set = new StepperSettings { Method = "rk4ip", FixedSteps = 2 };
                    var lin = Steppers.Propagate(VecProblem(g, basis, L, false, false), st, set, new StepStatistics());
                    var offO = Steppers.Propagate(VecProblem(g, basis, L, true, false), st, set, new StepStatistics());
                    var onO = Steppers.Propagate(VecProblem(g, basis, L, true, true), st, set, new StepStatistics());
                    int M = basis.M; var xl = new Complex[M * n]; var xo = new Complex[M * n]; var xn = new Complex[M * n];
                    Array.Copy(lin, 0, xl, 0, M * n); Array.Copy(offO, 0, xo, 0, M * n); Array.Copy(onO, 0, xn, 0, M * n);
                    basis.ToSpace(xl, n); basis.ToSpace(xo, n); basis.ToSpace(xn, n);
                    int c = (basis.Nx / 2) * basis.Ny + basis.Ny / 2; Assert.Close(0, basis.Radius[c], 0, 1e-12, "centre pixel is the axis");
                    var e1off = xo[c * n + b] - xl[c * n + b]; var e1on = xn[c * n + b] - xl[c * n + b];
                    double rel = ((e1on - e1off) / e1off).Real; chg[th0] = rel;
                    double want = (circ ? -1.0 : -4.0 / 3) * th0 * th0;
                    Console.WriteLine("  [G6.3 " + (circ ? "circular" : "x-linear") + ", theta0 " + th0 + "] relative change " + rel.ToString("G5") + " vs leading order " + want.ToString("G5") + " (ratio " + (rel / want).ToString("G4") + ")");
                    if (th0 == 0.1) Assert.Close(want, rel, 0.10, 0, (circ ? "circular" : "x-linear") + " theta0 = 0.1: relative change of the on-axis nonlinear phase " + rel.ToString("G5") + " vs " + want.ToString("G5"));
                }
                double rr = chg[0.2] / chg[0.1];
                Assert.True(rr > 3 && rr < 5, (circ ? "circular" : "x-linear") + ": the change grows as theta0^2: " + rr.ToString("G3"));
            }
        }

        [Test(Category = "transverse", Reference = "refusals of transverse.longitudinal and the device reason", Tolerance = "text")]
        public void Longitudinal_Refusals_AndDeviceReason()
        {
            var g = Grid(); int n = g.N; var cart = Cart(16, 5 * Lam, true); var rad = new RadialBasis(32, 20 * Lam);
            var kerr = new NonlinearMedium { N2 = KerrN2, EnableSelfSteepening = false, EnableRaman = false };
            Func<ITransverseBasis, NonlinearMedium, bool, SpatialEnvelopeProblem> make = (bs, med, up) =>
                new SpatialEnvelopeProblem(g, bs, med, 1e-6, new double[n], Enumerable.Repeat(1.0, n).ToArray(), _ => 1.0, false, 0, 0, "plate", null, false, null, null, up, true);
            Action<string, Action, string[]> refuses = (what, a, words) =>
            {
                try { a(); } catch (InvalidOperationException ex) { foreach (var w in words) Assert.True(ex.Message.Contains(w), what + ": message lacks '" + w + "': " + ex.Message); return; }
                throw new AssertionException(what + ": nothing thrown");
            };
            refuses("radial model", () => make(rad, kerr, true), new[] { "plate", "transverse.longitudinal", "cartesian" });
            refuses("envelope equation", () => make(cart, kerr, false), new[] { "plate", "transverse.longitudinal", "uppe" });
            var silica = MaterialLibrary.BuiltIn("FusedSilica"); var raman = new NonlinearMedium { N2 = KerrN2, EnableSelfSteepening = false, EnableRaman = true, RamanFraction = silica.RamanFraction, Raman = silica.Raman };
            refuses("Raman", () => make(cart, raman, true), new[] { "plate", "transverse.longitudinal", "Raman", "physics.raman" });
            var plasma = new NonlinearMedium { N2 = KerrN2, EnableSelfSteepening = false, EnableRaman = false };
            plasma.ExtraResponses.Add(new PlasmaResponse { CollisionTimeS = 1e-15, DrudeMassRatio = 0.5 });
            refuses("plasma", () => make(cart, plasma, true), new[] { "plate", "transverse.longitudinal", "plasma" });
            var ok = make(cart, kerr, true);
            Assert.True(ok.DeviceUnsupportedReason != null && ok.DeviceUnsupportedReason.Contains("longitudinal"), "device reason: " + ok.DeviceUnsupportedReason);
            Assert.True(ok.DeviceSpec() == null, "no device spec");
            // through the engine: the key reaches the element and a radial grid is refused with the element's name
            var tv = O("model", "radial", "points", 48, "radiusM", 20e-6, "equation", "uppe", "longitudinal", true);
            var sys = Sys(O("id", "plate", "type", "bulk", "material", "FusedSilica", "lengthM", 1e-6, "beam", O("kind", "gaussian", "w0M", 5e-6), "transverse", tv));
            try { Go(sys, Spec(O("shape", "gaussian", "centerWavelengthM", 1030e-9, "durationFwhmS", 100e-15, "energyJ", 1e-9, "polarization", "x"), O("physics", O("raman", false)))); throw new AssertionException("engine: radial grid with longitudinal was not refused"); }
            catch (AssertionException) { throw; }
            catch (Exception ex) { Assert.True(ex.Message.Contains("transverse.longitudinal") && ex.Message.Contains("cartesian"), "engine message: " + ex.Message); }
        }
    }
}
