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
    }
}
