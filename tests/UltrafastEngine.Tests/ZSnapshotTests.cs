using System;
using System.Linq;
using UltrafastEngine.Engine;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    /// <summary>outputs.zSnapshots (Engine/ZSnapshots.cs): the field along z inside a nonlinear element. The snapshot at z = L is the element
    /// output, SPM broadening along z follows Agrawal's Gaussian formula, the memory estimate counts the snapshots. docs/reference/outputs.md.</summary>
    [TestArea("Outputs: z snapshots")]
    public class ZSnapshotTests
    {
        private const double Lam = 1030e-9, N2 = 2.5e-20, Area = 1e-8;
        private static double Gamma => N2 * W(Lam) / (C * Area);

        private static RunResult Run(double phi, int snaps, string method = "adaptive", string field = "envelope", string[] only = null, double fwhmS = 100e-15)
        {
            double L = 0.01, p0 = phi / (Gamma * L);
            var o = O("physics", O("selfSteepening", false, "raman", false, "fieldMode", field), "outputs", O("zSnapshots", snaps), "stepper", O("method", method));
            if (only != null) o.GetObject("outputs").Set("zSnapshotElements", new JsonArray(only.Select(s => (JsonValue)s).ToArray()));
            return Go(PropagationTests.FlatKerrSystem(L), Spec(O("shape", "gaussian", "centerWavelengthM", Lam, "durationFwhmS", fwhmS, "peakPowerW", p0), o));
        }

        private static double[] Arr(RunResult r, string name) => r.Records[0].Arrays.First(a => a.Name == "el_nl_zsnap_" + name).Data;

        [Test(Reference = "the snapshot at z = L is the element output (same array)", Tolerance = "1e-12 relative, adaptive and fixed steppers")]
        public void LastSnapshot_EqualsTheElementOutput()
        {
            foreach (var method in new[] { "adaptive", "rk4ip" })
            {
                var r = Run(5.0, 6, method);
                var re = Arr(r, "ax_re"); var im = Arr(r, "ax_im"); int n = r.Output.Grid.N;
                double max = 0, err = 0;
                for (int i = 0; i < n; i++)
                {
                    var a = r.Output.Ax[i]; max = Math.Max(max, a.Magnitude);
                    err = Math.Max(err, Math.Abs(re[5 * n + i] - a.Real) + Math.Abs(im[5 * n + i] - a.Imaginary));
                }
                Assert.Less(err / max, 1e-12, method + ": last snapshot minus output");
                var z = Arr(r, "z_m");
                Assert.Close(0.01, z[5], 1e-15, 0, "last position is L");
                Assert.Close(0.01 / 6, z[0], 1e-12, 0, "first position is L / N");
            }
        }

        [Test(Reference = "the stepper's own state at z = L (before the Post terms) equals the output of an element with none: the snapshot run reproduces the run without snapshots", Tolerance = "adaptive 1e-5, fixed 1e-12 relative")]
        public void Snapshots_DoNotChangeTheResult()
        {
            foreach (var (method, tol) in new[] { ("adaptive", 1e-5), ("rk4ip", 1e-12) })
            {
                var with = Run(5.0, 7, method);
                double L = 0.01, p0 = 5.0 / (Gamma * L);
                var plain = Go(PropagationTests.FlatKerrSystem(L), Spec(O("shape", "gaussian", "centerWavelengthM", Lam, "durationFwhmS", 100e-15, "peakPowerW", p0),
                    O("physics", O("selfSteepening", false, "raman", false), "stepper", O("method", method))));
                double max = plain.Output.Ax.Max(a => a.Magnitude), err = 0;
                for (int i = 0; i < plain.Output.Ax.Length; i++) err = Math.Max(err, (plain.Output.Ax[i] - with.Output.Ax[i]).Magnitude);
                Assert.Less(err / max, tol, method + ": output with snapshots minus without");
            }
        }

        [Test(Reference = "Agrawal, Nonlinear Fiber Optics, eq. 4.1.15: rms spectral width of a Gaussian pulse in SPM, sqrt(1 + 4/(3 sqrt 3) phi(z)^2), phi linear in z; power unchanged without dispersion", Tolerance = "1 % in width at every z, 1e-6 in power")]
        public void SpmBroadeningAlongZ_FollowsTheAnalyticFormula()
        {
            double phi = 5.0; int ns = 8;
            var r = Run(phi, ns);
            int n = r.Output.Grid.N;
            var re = Arr(r, "ax_re"); var im = Arr(r, "ax_im"); var w = Arr(r, "omega_radPerS"); var pw = Arr(r, "power_w");
            double Rms(int k)
            {
                double s = 0, m = 0, v = 0;
                for (int i = 0; i < n; i++) { double a = re[k * n + i] * re[k * n + i] + im[k * n + i] * im[k * n + i]; s += a; m += a * w[i]; }
                m /= s;
                for (int i = 0; i < n; i++) { double a = re[k * n + i] * re[k * n + i] + im[k * n + i] * im[k * n + i]; v += a * (w[i] - m) * (w[i] - m); }
                return Math.Sqrt(v / s);
            }
            double w0 = RmsSpectralWidth(r.Input);
            var pin = PulseMetrics.TemporalPower(r.Input);
            for (int k = 0; k < ns; k++)
            {
                double ph = phi * (k + 1) / ns;
                Assert.Close(Math.Sqrt(1 + 4.0 / (3 * Math.Sqrt(3)) * ph * ph), Rms(k) / w0, 0.01, 0, "rms broadening at snapshot " + k);
                double dmax = 0, pk = pin.Max();
                for (int i = 0; i < n; i++) dmax = Math.Max(dmax, Math.Abs(pw[k * n + i] - pin[i]));
                Assert.Less(dmax / pk, 1e-6, "power is unchanged along z (no dispersion), snapshot " + k);
            }
        }

        [Test(Reference = "the carrier-resolved field model takes the same snapshots; its last one is the output", Tolerance = "1e-12 relative")]
        public void CarrierResolved_LastSnapshotEqualsTheOutput()
        {
            var r = Run(2.0, 3, "adaptive", "field");
            var re = Arr(r, "ax_re"); int n = r.Output.Grid.N; double max = r.Output.Ax.Max(a => a.Magnitude), err = 0;
            for (int i = 0; i < n; i++) err = Math.Max(err, Math.Abs(re[2 * n + i] - r.Output.Ax[i].Real));
            Assert.Less(err / max, 1e-12, "last snapshot minus output");
            Assert.True(Arr(r, "power_w").Length == 3 * n, "three snapshots of the grid");
        }

        [Test(Reference = "linear Gaussian pulse in a beta2 medium: rms width sqrt(1 + (z / L_D)^2) of the input (Agrawal 3.2.?), the lab-frame field at each z", Tolerance = "1 % at every snapshot")]
        public void DispersionAlongZ_FollowsTheGaussianBroadening()
        {
            double beta2 = 1e-24, L = 0.01, fwhm = 100e-15, t0 = fwhm / 1.6651, ld = t0 * t0 / beta2; int ns = 5;
            var sys = PropagationTests.FlatKerrSystem(L, 1e-30, PropagationTests.Beta2Material(beta2, 1e-30), "custom");
            var r = Go(sys, Spec(O("shape", "gaussian", "centerWavelengthM", Lam, "durationFwhmS", fwhm, "peakPowerW", 1e3),
                O("physics", O("selfSteepening", false, "raman", false), "outputs", O("zSnapshots", ns))));
            int n = r.Output.Grid.N; var t = Arr(r, "time_s"); var pw = Arr(r, "power_w");
            double Rms(double[] p, int off) { double s0 = 0, m = 0, v = 0; for (int i = 0; i < n; i++) { s0 += p[off + i]; m += p[off + i] * t[i]; } m /= s0; for (int i = 0; i < n; i++) v += p[off + i] * (t[i] - m) * (t[i] - m); return Math.Sqrt(v / s0); }
            double w0 = Rms(PulseMetrics.TemporalPower(r.Input), 0);
            for (int k = 0; k < ns; k++)
            {
                double z = L * (k + 1) / ns;
                Assert.Close(Math.Sqrt(1 + (z / ld) * (z / ld)), Rms(pw, k * n) / w0, 0.01, 0, "temporal rms width at snapshot " + k);
            }
        }

        [Test(Reference = "hand count: snapshots x grid points x 40 B per selecting element; element list restricts; off when 0", Tolerance = "exact")]
        public void MemoryEstimate_CountsTheSnapshots()
        {
            double L = 0.01;
            var sys = PropagationTests.FlatKerrSystem(L);
            CompiledRun Comp(JsonObject outputs) => Compiler.Compile(sys, Spec(O("shape", "gaussian", "centerWavelengthM", Lam, "durationFwhmS", 100e-15, "peakPowerW", 1e5), O("grid", O("auto", false, "n", 2048, "windowS", 5e-12), "outputs", outputs)));
            var m = Comp(O("zSnapshots", 50)).Memory;
            Assert.Equal(40L * 2048 * 50, m.SnapshotBytes, "one element, 50 snapshots");
            Assert.Equal(m.PulseBytes + m.ProfileBytes + m.WorkspaceBytes + m.TailBytes + m.InstrumentBytes + m.SnapshotBytes, m.TotalBytes, "total includes it");
            Assert.True(m.Summary().Contains("z snapshots"), "summary names them");
            Assert.Equal(0L, Comp(O("zSnapshots", 50, "zSnapshotElements", A("other"))).Memory.SnapshotBytes, "an element list that excludes it");
            Assert.Equal(0L, Comp(O("zSnapshots", 0)).Memory.SnapshotBytes, "off");
        }

        [Test(Reference = "an id in outputs.zSnapshotElements that is not a nonlinear propagating element is reported", Tolerance = "exact")]
        public void UnknownElement_WarnsWithTheFix()
        {
            var r = Run(1.0, 4, only: new[] { "nl", "missing" });
            Assert.True(r.Warnings.Any(x => x.Contains("'missing'") && x.Contains("Name such an element")), "warning for the unmatched id");
            Assert.False(r.Warnings.Any(x => x.Contains("'nl'") && x.Contains("zSnapshot")), "none for the one that works");
        }
    }
}
