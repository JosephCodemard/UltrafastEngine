// ProfileSpectralInterpolationTests.cs -- the carried transverse profile between its stored frequencies (TransverseProfile.At / Interpolate).
//
// A profile is stored at up to transverse.spectralSamples frequencies and expanded onto every frequency of the grid before a nonlinear spatial
// element runs. A beam with a wavefront curvature carries the phase k(omega) r^2 / 2R, so the phase at a point turns between neighbouring
// stored frequencies by delta(r) = d_omega n r^2 / (2 c R) (the pulse-front delay times the sample spacing), about 0.9 rad at r = w for
// w = 5 mm, R = 0.18 m in glass and 48 samples of a 100 fs pulse. Interpolating the phasors on a straight line lost magnitude off the axis
// (~delta^2 t (1 - t) / 2) and the renormalisation moved it onto the axis, so the on-axis Kerr B came out 5 % too high at 48 samples and
// 18 % at 24. The profile is now interpolated by magnitude and phase (exact for a phase linear in omega).
//
// References: the B-integral of a Gaussian beam with curvature, B = k0 n2 (2 P / (pi w0^2)) integral (w0 / w(z))^2 dz with
// q(z) = q0 + z, 1 / q0 = 1 / R + 2 i / (k w0^2), k = n omega0 / c (Siegman, Lasers, ch. 17 and 20); the 1-D element with the tracked beam
// behind a curved front face (paraxial refraction at a sphere); the closed-form phase step of the curvature phase.
// Main class: ProfileSpectralInterpolationTests.

using System;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;
using UltrafastEngine.Transverse;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Transverse profile between its stored frequencies")]
    public class ProfileSpectralInterpolationTests
    {
        private const double Lam = 1030e-9, N = 1.5, Tau = 100e-15;

        private static SystemDescription Sys(double n2, JsonObject element)
        {
            var o = O("format", "ultrafast-system", "version", 2, "name", "profile interpolation", "materials", O("kerrglass", FlatMaterial(n2, N)));
            o.Set("elements", new JsonArray(new JsonValue[] { element }));
            return SystemDescription.FromJson(o);
        }

        private static JsonObject Radial(int samples, JsonObject initial = null)
        {
            var t = O("model", "radial", "points", 192, "radiusM", 12.5e-3);
            if (samples > 0) t.Set("spectralSamples", samples);
            if (initial != null) t.Set("initialProfile", initial);
            return t;
        }

        // ------------------------------------------------------------------------------------------ the interpolation itself

        [Test(Category = "transverse", Reference = "a phase linear in omega, phi_m(omega) = tau_m (omega - omega0), with steps up to 2.5 rad between samples and a magnitude that changes linearly: the magnitude-and-phase interpolation reproduces it between the samples; the straight line between the phasors does not (it loses |P| as cos(delta / 2) at t = 1/2)", Tolerance = "1e-12 (round-off); the straight line is off by more than 10 % at the largest step")]
        public void Interpolate_PhaseLinearInFrequency_IsExact()
        {
            double w0 = W(Lam), dw = 1e12;
            var omegas = Enumerable.Range(0, 5).Select(f => w0 + (f - 2) * dw).ToArray();
            var basis = new RadialBasis(16, 1e-3);
            int M = basis.M, nf = omegas.Length;
            double TauM(int m) => 2.5 / dw * m / (M - 1.0);                  // step tau_m dw from 0 to 2.5 rad
            double Mag(int m, double w) => (1 + 0.1 * m) * (1 + 0.2 * (w - w0) / dw / 2);
            var data = new Complex[M * nf];
            for (int m = 0; m < M; m++) for (int f = 0; f < nf; f++) data[m * nf + f] = Complex.FromPolarCoordinates(Mag(m, omegas[f]), TauM(m) * (omegas[f] - w0));
            double worstLinear = 0;
            foreach (double t in new[] { 0.0, 0.25, 0.5, 0.9 })
            {
                double w = omegas[1] + t * dw;
                for (int m = 0; m < M; m++)
                {
                    var exact = Complex.FromPolarCoordinates(Mag(m, w), TauM(m) * (w - w0));
                    var v = TransverseProfile.Interpolate(data[m * nf + 1], data[m * nf + 2], t);
                    Assert.Close(0, (v - exact).Magnitude / exact.Magnitude, 0, 1e-12, "magnitude-and-phase interpolation at t = " + t + ", point " + m);
                    var lin = data[m * nf + 1] * (1 - t) + data[m * nf + 2] * t;
                    worstLinear = Math.Max(worstLinear, (lin - exact).Magnitude / exact.Magnitude);
                }
            }
            Assert.Greater(worstLinear, 0.1, "the straight line between the phasors is off at the 2.5 rad step (" + worstLinear.ToString("G3") + "), so the test can tell");
            // ends and degenerate values
            Complex a = new Complex(0.3, -0.4), b = new Complex(-0.2, 0.7);
            Assert.True(TransverseProfile.Interpolate(a, b, 0) == a, "t = 0 returns the first sample exactly");
            Assert.Close(0, (TransverseProfile.Interpolate(a, b, 1) - b).Magnitude, 0, 1e-15, "t = 1 returns the second sample");
            Assert.True(TransverseProfile.Interpolate(Complex.Zero, b, 0.3) == b * 0.3, "a zero sample: the straight line");
            var tiny = new Complex(0, -1e-5);
            Assert.True(TransverseProfile.Interpolate(a, tiny, 0.5) == a * 0.5 + tiny * 0.5, "a value below 1 % of its neighbour (phase not defined): the straight line");
        }

        [Test(Category = "transverse", Reference = "phase step of the curvature phase k(omega) r^2 / 2R between stored frequencies d_omega apart: n r^2 d_omega / (2 c R); its rms over the weights |P|^2 of a Gaussian of radius w (r^2 has rms w^2 / sqrt 2) is n w^2 d_omega / (2 sqrt 2 c R); the interpolation error (in magnitude and phase) of a phase linear in omega is 0", Tolerance = "2e-3 (the radial quadrature of r^4 on 256 points to 4.5 w; the step, 0.25 rad, stays below pi over the beam); 1e-12")]
        public void SpectralPhaseStep_OfACurvedGaussian_MatchesTheClosedForm()
        {
            double w = 5e-3, R = 0.18, w0 = W(Lam), dw = 1e12;
            var basis = new RadialBasis(256, 4.5 * w);
            var omegas = Enumerable.Range(0, 9).Select(f => w0 + (f - 4) * dw).ToArray();
            var p = TransverseOps.FromShape(basis, null, w, w, R, _ => N, omegas, "test");
            double expected = N * w * w * dw / (2 * Math.Sqrt(2) * C * R);
            Assert.Close(expected, TransverseOps.SpectralPhaseStep(p), 2e-3, 0, "rms phase step (" + expected.ToString("G4") + " rad)");
            Assert.Close(0, TransverseOps.InterpolationError(p, alongPhase: true), 0, 1e-12, "a phase linear in omega is interpolated exactly in magnitude and phase");
            Assert.Greater(TransverseOps.InterpolationError(p), 1e-3, "the straight-line measure sees the profile change with frequency");
        }

        // ------------------------------------------------------------------------------------------ through the engine

        private static double ClosedFormB(double w, double R, double d, double n2, double energyJ)
        {
            double k = N * W(Lam) / C, k0 = W(Lam) / C, p = 2 * Math.Sqrt(Math.Log(2) / Math.PI) * energyJ / Tau;
            var inv0 = 1 / R + new Complex(0, 2 / (k * w * w)); var q0 = 1 / inv0;
            int steps = 4000; double acc = 0;
            for (int i = 0; i < steps; i++) { var q = q0 + (i + 0.5) * d / steps; acc += (1 / q).Imaginary / inv0.Imaginary * d / steps; }
            return k0 * n2 * 2 * p / (Math.PI * w * w) * acc;
        }

        [Test(Category = "transverse", Reference = "B-integral of a Gaussian beam with wavefront curvature through a thin Kerr plate, k0 n2 (2 P / (pi w0^2)) integral (w0 / w(z))^2 dz, q(z) = q0 + z, 1 / q0 = 1 / R + 2 i / (k w0^2) (Siegman, Lasers, ch. 17, 20): initialProfile radiusM 5 mm, radiusOfCurvatureM 0.18 m, n = 1.5, d = 0.5 mm, 100 fs; with 24 and 192 stored frequencies the same B", Tolerance = "1e-3 (reached: -3.4e-4 at 24, 48 and 192 samples, the radial sampling of the 192-point grid (-1e-5 on 512 points); before the fix +4.9 % at 48 samples)")]
        public void CurvedInitialProfile_KerrB_MatchesTheClosedForm_AtAnySampleCount()
        {
            double w = 5e-3, R = 0.18, d = 5e-4, n2 = 3e-20, e = 0.05;
            var spec = Spec(Gauss(Lam, Tau, e), O("physics", O("selfSteepening", false, "raman", false)));
            Results.RunResult Run(int samples) => Go(Sys(n2, O("id", "plate", "type", "bulk", "material", "kerrglass", "lengthM", d, "transverse", Radial(samples, O("kind", "gaussian", "radiusM", w, "radiusOfCurvatureM", R)))), spec);
            double bc = ClosedFormB(w, R, d, n2, e);
            var r48 = Run(0); double b48 = r48.Records[0].BIntegralRad;
            Assert.Close(bc, b48, 1e-3, 0, "B with the default 48 stored frequencies against the closed form (" + bc.ToString("G6") + " rad)");
            double b24 = Run(24).Records[0].BIntegralRad, b192 = Run(192).Records[0].BIntegralRad;
            Assert.Close(b192, b24, 1e-3, 0, "B with 24 against 192 stored frequencies");
            Assert.Close(bc, b192, 1e-3, 0, "B with 192 stored frequencies against the closed form");
            Assert.True(r48.Records[0].Values.ContainsKey("spectralPhaseStepRad") && r48.Records[0].Values.ContainsKey("spectralSamplingError"), "the element reports the sampling of its starting profile");
        }

        [Test(Category = "transverse", Reference = "on the axis a plano-convex piece is d thick: the spatial element's B (thickness-scaled n2, the profile built from the tracked beam behind the curved front face, R = 0.06 m, w = 5 mm, d = 0.5 mm, 100 fs) equals the 1-D element's B with the same tracked beam", Tolerance = "1e-3 (reached: 3e-6 at 24, 48 and 192 samples on the 192-point grid; before the fix +4.9 % at 48 and +18 % at 24); 24 samples warn and name transverse.spectralSamples")]
        public void CurvedPlate_SpatialOnAxisB_EqualsTheOneDimensionalB_AtTheDefaultSamples()
        {
            var spec = Spec(Gauss(Lam, Tau, 10e-3), O("inputBeam", O("kind", "gaussian", "w0M", 5e-3), "physics", O("selfSteepening", false, "raman", false)));
            JsonObject Plate(int samples)
            {
                var o = O("id", "plate", "type", "bulk", "material", "kerrglass", "lengthM", 5e-4, "faces", O("front", O("radiusOfCurvatureM", 0.06, "fresnel", false), "back", O("fresnel", false)));
                if (samples >= 0) o.Set("transverse", Radial(samples));
                return o;
            }
            double b1 = Go(Sys(5e-19, Plate(-1)), spec).Records[0].BIntegralRad;
            var rs = Go(Sys(5e-19, Plate(0)), spec);
            Assert.Greater(b1, 1, "B is visible");
            Assert.Close(b1, rs.Records[0].BIntegralRad, 1e-3, 0, "spatial (48 stored frequencies) against 1-D B on the axis");
            var r24 = Go(Sys(5e-19, Plate(24)), spec);
            Assert.Close(b1, r24.Records[0].BIntegralRad, 1e-3, 0, "spatial (24 stored frequencies) against 1-D B on the axis");
            Assert.Greater(r24.Records[0].Values["spectralPhaseStepRad"], 1.0, "24 samples: the phase step is above the warning limit");
            Assert.True(r24.Warnings.Any(x => x.Contains("'plate'") && x.Contains("stored frequencies of the starting transverse profile") && x.Contains("transverse.spectralSamples")), "24 samples: a warning that names the fix");
            Assert.False(rs.Warnings.Any(x => x.Contains("stored frequencies of the starting transverse profile")), "48 samples: no sampling warning");
        }
    }
}
