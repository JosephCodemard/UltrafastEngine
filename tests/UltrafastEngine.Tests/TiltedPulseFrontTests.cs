// Gates of the tilted-pulse-front model (pulseFrontTiltDeg, docs/reference/thz.md): the untilted element is unchanged, the
// pump's group delay and dispersion, the angular-dispersion term against the beam tracking, and the phase matching.
using System;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Engine;
using UltrafastEngine.Serialization;
using UltrafastEngine.Specs;
using UltrafastEngine.Materials;
using UltrafastEngine.Models;
using UltrafastEngine.Optics;
using UltrafastEngine.Physics;
using UltrafastEngine.Results;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Nonlinear propagation")]
    public sealed class TiltedPulseFrontTests
    {
        private const double Eps0 = 8.8541878128e-12, Lam = 1.03e-6;

        /// <summary>One chi(2) bulk element; tiltDeg &lt; 0: no pulseFrontTiltDeg key.</summary>
        private static (SystemDescription Sys, RunSpec Run) Setup(object material, double L, double deff, double tiltDeg, double T, double E, double window)
        {
            var el = O("id", "x", "type", "bulk", "material", "m", "lengthM", L, "beam", O("kind", "constant", "areaM2", 1e-10),
                "timeResponse", O("kind", "chi2", "deffPmPerV", deff));
            if (tiltDeg >= 0) el.Set("pulseFrontTiltDeg", tiltDeg);
            var o = O("format", "ultrafast-system", "version", 2, "name", "tpf", "materials", O("m", (JsonValue)material));
            o.Set("elements", A(el));
            return (SystemDescription.FromJson(o), Spec(Gauss(Lam, T, E), O("physics", O("fieldMode", "carrier", "raman", false, "selfSteepening", true),
                "grid", O("n", 4096, "windowS", window), "compute", O("backend", "cpu"))));
        }

        private static JsonObject Split(double no, double nT) => O("index", O("kind", "split", "crossoverHz", 50e12, "below", nT, "above", no), "n2", 0.0);

        [Test(Reference = "pulseFrontTiltDeg 0 is the element without the key", Tolerance = "bit-identical")]
        public void ZeroTilt_IsTheUntiltedElement()
        {
            var (s0, r0) = Setup(Split(2.0, 2.2), 1e-3, 2.0, -1, 1e-12, 2e-6, 20e-12);
            var (s1, r1) = Setup(Split(2.0, 2.2), 1e-3, 2.0, 0.0, 1e-12, 2e-6, 20e-12);
            var a = Go(s0, r0); var b = Go(s1, r1);
            Assert.True(a.Output.Ax.SequenceEqual(b.Output.Ax), "output field");
            double[] Low(RunResult r) => r.Records[0].Arrays.First(x => x.Name.EndsWith("lowFrequencySpectrum", StringComparison.Ordinal)).Data;
            Assert.True(Low(a).SequenceEqual(Low(b)), "low-frequency output");
        }

        [Test(Reference = "a tilted pulse front without a chi(2) response, or in the envelope model, is refused")]
        public void TiltWithoutChi2OrInTheEnvelopeModel_IsAnError()
        {
            var (sys, run) = Setup(Split(2.0, 2.2), 1e-3, 2.0, 60.0, 1e-12, 2e-6, 20e-12);
            run.Physics.FieldMode = "envelope";
            Assert.Throws<ModelException>(() => Compiler.Compile(sys, run));
            var o = O("format", "ultrafast-system", "version", 2, "name", "tpf", "materials", O("m", (JsonValue)Split(2.0, 2.2)));
            o.Set("elements", A(O("id", "x", "type", "bulk", "material", "m", "lengthM", 1e-3, "pulseFrontTiltDeg", 60.0)));
            Assert.Throws<ModelException>(() => Compiler.Compile(SystemDescription.FromJson(o), Spec(Gauss(Lam, 1e-12, 1e-9))));
        }

        [Test(Reference = "Ravi et al., arXiv:1406.1439, eq. (1): pump group delay L n_g / (c cos g), GDD L (beta2 / cos g - n_g^2 tan^2 g / (w0 c n0))", Tolerance = "delay 1e-9, GDD 1e-6")]
        public void GroupDelayAndGdd_AreTheTiltedModel()
        {
            double L = 1e-3, tilt = 60.0, g = tilt * Math.PI / 180;
            var silica = O("index", O("kind", "library", "name", "FusedSilica"), "n2", 0.0);
            var (sys, run) = Setup(silica, L, 0.0, tilt, 100e-15, 1e-15, 20e-12);
            var compiled = Compiler.Compile(sys, run);
            var m = compiled.Elements[0].Nonlinear.Material;
            var r = Go(sys, run);
            var grid = r.Input.Grid; var w = grid.OmegaAbsolute;
            double w0 = grid.ReportOmega, h = 1e-3 * w0;   // the pulse carrier
            double K(double x) => x * m.IndexAt(x) / C;
            double k2 = (-K(w0 + 2 * h) + 16 * K(w0 + h) - 30 * K(w0) + 16 * K(w0 - h) - K(w0 - 2 * h)) / (12 * h * h);
            double ng = m.GroupIndexAt(w0), n0 = m.IndexAt(w0), t = Math.Tan(g);
            double expectedGdd = L * (k2 / Math.Cos(g) - ng * ng * t * t / (w0 * C * n0));
            Assert.Close(L * ng / (C * Math.Cos(g)), r.Records[0].ArrivalS, 1e-9, 0, "group delay");

            double peak = r.Input.Ax.Max(z => z.Magnitude), rms = RmsSpectralWidth(r.Input);
            var used = Enumerable.Range(0, grid.N).Where(i => Math.Abs(w[i] - w0) < 3 * rms).OrderBy(i => w[i]).ToArray();
            var phase = used.Select(i => (r.Output.Ax[i] / r.Input.Ax[i]).Phase).ToArray();
            for (int k = 1; k < phase.Length; k++) phase[k] -= 2 * Math.PI * Math.Round((phase[k] - phase[k - 1]) / (2 * Math.PI));
            var x = used.Select(i => (w[i] - w0) / (3 * rms)).ToArray();
            double gdd = 2 * PolyFit(x, phase, 6)[2] / (9 * rms * rms);
            Assert.Close(expectedGdd, gdd, 1e-6, 0, "GDD");
        }

        private static double[] PolyFit(double[] x, double[] y, int degree)
        {
            int n = degree + 1; var a = new double[n, n + 1];
            for (int k = 0; k < x.Length; k++)
                for (int i = 0; i < n; i++)
                {
                    for (int j = 0; j < n; j++) a[i, j] += Math.Pow(x[k], i + j);
                    a[i, n] += y[k] * Math.Pow(x[k], i);
                }
            for (int i = 0; i < n; i++)
                for (int r = 0; r < n; r++)
                {
                    if (r == i) continue;
                    double f = a[r, i] / a[i, i];
                    for (int j = i; j <= n; j++) a[r, j] -= f * a[i, j];
                }
            return Enumerable.Range(0, n).Select(i => a[i, n] / a[i, i]).ToArray();
        }

        [Test(Reference = "beam tracking (Treacy-tested): a beam with angular dispersion d theta / dw = -(n_g / n) tan g / w0 through L has GDD -k0 n (d theta / dw)^2 L", Tolerance = "1e-8 (finite differences of the ray bundle)")]
        public void AngularDispersionGdd_EqualsTheTrackedBeamValue()
        {
            double L = 1e-3, n = 1.45, w0 = 2 * Math.PI * C / Lam;
            var (sys, run) = Setup(FlatMaterial(0, n), L, 0.0, 0.0, 100e-15, 1e-15, 20e-12);
            var m = Compiler.Compile(sys, run).Elements[0].Nonlinear.Material;
            foreach (double tilt in new[] { 10.0, 20.0, 30.0 })
            {
                double g = tilt * Math.PI / 180;
                var term = new TiltedPulseFrontTerm(m, L, g, w0, 0.5 * w0);
                // a grating that leaves the carrier along the normal, angular dispersion 2 pi c / (w0^2 period) in air = n times that in the medium
                double period = Lam / (n * Math.Tan(g) / n * m.GroupIndexAt(w0));
                var beam = new BeamState(new Complex(0, 1), new Complex(0, 1), Lam);
                beam.Grating(Math.Asin(-Lam / period), period, 1, true);
                beam.TakePendingDispersion();
                Assert.Close(m.GroupIndexAt(w0) * Math.Tan(g) / w0, Math.Abs(beam.Fx), 1e-12, 0, "reduced angular dispersion");
                beam.Propagate(L, n, _ => n);
                double tracked = beam.TakePendingDispersion().Gdd - 2 * beam.K0 * beam.Fx * beam.Ex;
                Assert.Close(tracked, term.AngularDispersionGddS2, 1e-8, 0, "GDD at " + tilt + " deg");
                Assert.Less(tracked, 0.0, "negative");
            }
        }

        [Test(Reference = "Ravi et al., arXiv:1406.1439: phase matching at n_THz cos g = n_g; e(W) = e_pm sqrt(n0 / n_T) (exp(i dk L) - 1) / (i dk L), dk = W (n_T - n_o / cos g) / c", Tolerance = "1e-3 of the peak of the phase-matched spectrum")]
        public void OpticalRectification_PhaseMatchesAtCosGammaEqualsNgOverNThz()
        {
            // weak pump: with a constant optical index the second harmonic is phase matched too and depletes it (5 % at 2 uJ)
            double T = 1e-12, E = 2e-10, area = 1e-10, L = 1e-3, d = 2.0, no = 2.0, nT = 4.0;
            double kappa = d * 1e-12 / no / Math.Sqrt(no * C * Eps0 * area);
            var atThz = new System.Collections.Generic.List<double>();
            foreach (double tilt in new[] { 55.0, 60.0, 65.0 })
            {
                var (sys, run) = Setup(Split(no, nT), L, d, tilt, T, E, 30e-12);
                var r = Go(sys, run);
                var rec = r.Records[0];
                var f = rec.Arrays.First(a => a.Name.EndsWith("lowFrequencyFrequencyHz", StringComparison.Ordinal)).Data;
                var s = rec.Arrays.First(a => a.Name.EndsWith("lowFrequencySpectrum", StringComparison.Ordinal)).Data;
                double energy = r.Input.TotalEnergyJ(), sigma = T / (2 * Math.Sqrt(2 * Math.Log(2)));
                double peak = 0, worst = 0;
                for (int k = 1; k < f.Length && f[k] < 1e12; k++)
                {
                    double w = 2 * Math.PI * f[k], dk = w * (nT - no / Math.Cos(tilt * Math.PI / 180)) / C;
                    Complex pm = Complex.ImaginaryOne * w * kappa * L / C * energy * Math.Exp(-0.5 * w * w * sigma * sigma) * Math.Sqrt(no / nT);   // the record is power in the medium (n_T)
                    Complex mismatch = Math.Abs(dk * L) < 1e-9 ? 1 : (Complex.Exp(Complex.ImaginaryOne * dk * L) - 1) / (Complex.ImaginaryOne * dk * L);
                    peak = Math.Max(peak, pm.Magnitude);
                    worst = Math.Max(worst, (new Complex(s[2 * k], s[2 * k + 1]) - pm * mismatch).Magnitude);
                }
                Assert.Less(worst / peak, 1e-3, "rectified spectrum at " + tilt + " deg");
                int at = Enumerable.Range(0, f.Length).OrderBy(k => Math.Abs(f[k] - 0.3e12)).First();
                atThz.Add(new Complex(s[2 * at], s[2 * at + 1]).Magnitude);
            }
            Assert.Greater(atThz[1], 1.5 * atThz[0], "60 deg = arccos(n_o / n_T) beats 55 deg");
            Assert.Greater(atThz[1], 1.5 * atThz[2], "and 65 deg");
        }
    }
}
