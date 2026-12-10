using System;
using System.IO;
using System.Linq;
using UltrafastEngine.Engine;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    /// <summary>The pedestal decomposition (WP MC2, analysis.pedestalDecomposition): sources that add incoherently are recovered exactly, by the
    /// energies per window and by the non-negative least-squares trace fit; the cross term of two satellites is reported as the interaction.</summary>
    [TestArea("Pedestal decomposition")]
    public class PedestalDecompositionTests
    {
        private const double Lam = 1030e-9;
        private const double PreDelay = 8e-12, PreLevel = 1e-3, Thick = 5e-3;

        [Test(Reference = "least squares with b = A x_true, x_true >= 0, is solved exactly; a negative unconstrained solution is clamped to 0 (Lawson and Hanson 1974)", Tolerance = "1e-10 relative")]
        public void Nnls_RecoversNonNegativeCoefficientsExactly()
        {
            var rnd = new Random(7);
            var a = Enumerable.Range(0, 200).Select(_ => new[] { rnd.NextDouble(), rnd.NextDouble() * 1e-6, rnd.NextDouble() * 1e3, rnd.NextDouble() }).ToArray();
            var xt = new[] { 0.5, 2.0, 1e-3, 0.0 };
            var b = a.Select(r => r.Zip(xt, (p, q) => p * q).Sum()).ToArray();
            var x = PedestalDecomposition.Nnls(a, b);
            for (int j = 0; j < 4; j++) Assert.Close(xt[j], x[j], 1e-10, 1e-12, "x" + j);
            // unconstrained solution of b = col0 - 3 col1 is (1, -3): the constrained one has x1 = 0
            var b2 = a.Select(r => r[0] - 3 * r[3]).ToArray();
            var x2 = PedestalDecomposition.Nnls(a.Select(r => new[] { r[0], r[3] }).ToArray(), b2);
            Assert.True(x2.All(v => v >= 0), "non-negative");
            Assert.Close(0.0, x2[1], 0, 1e-12, "clamped");
        }

        private static (RunResult R, JsonObject Values) Decompose(JsonObject decomposition, double lambdaPre = PreDelay)
        {
            var sys = Sys(O("id", "w", "type", "plate", "material", "FusedSilica", "thicknessM", Thick, "ghosts", true));
            var pulse = Gauss(Lam, 100e-15, 1e-6);
            pulse.Set("pedestal", A(O("kind", "prePulse", "delayS", lambdaPre, "relativeIntensity", PreLevel)));
            var run = O("physics", O("nonlinear", false), "analysis", O("pedestalDecomposition", decomposition));
            var r = Go(sys, Spec(pulse, run));
            var o = r.Instruments.First(i => i.Kind == "pedestalDecomposition");
            return (r, o.Values);
        }

        private static double Delay()
        {
            var fs = Materials.MaterialLibrary.BuiltIn("FusedSilica");
            return 2 * fs.GroupIndexAt(W(Lam)) * Thick / C;
        }

        [Test(Reference = "a pre-pulse of relative intensity 1e-3 carries 1e-3 of the pulse energy; the first ghost of a plate carries R^2 (R = ((n-1)/(n+1))^2) at 2 n_g d / c; two satellites in different windows add exactly, their product is the interaction in a third window", Tolerance = "0.1 % (pre-pulse), 3 % (ghost: normal-incidence Fresnel), 10 % (cross term)")]
        public void Decomposition_RecoversIndependentSatellitesAndReportsTheirProduct()
        {
            double dg = Delay(), w = 1.5e-12;
            var fs = Materials.MaterialLibrary.BuiltIn("FusedSilica");
            double n = fs.IndexAt(W(Lam)), R = Math.Pow((n - 1) / (n + 1), 2);
            var windows = new[] { new[] { -PreDelay - w, -PreDelay + w }, new[] { dg - w, dg + w }, new[] { dg - PreDelay - w, dg - PreDelay + w } };
            var (r, v) = Decompose(O("windowsS", JsonValue.FromMatrix(windows), "sources", A("input", "ghosts")));
            // the main pulse's energy: the run without satellites
            var e0 = Go(Sys(O("id", "w", "type", "plate", "material", "FusedSilica", "thicknessM", Thick)), Spec(Gauss(Lam, 100e-15, 1e-6), O("physics", O("nonlinear", false)))).Output.TotalEnergyJ();
            var ws = v.GetArray("windows").Select(x => x.AsObject()).ToList();
            Assert.Close(PreLevel * e0, ws[0].GetObject("aloneJ").GetDouble("input", 0), 1e-3, 0, "pre-pulse energy");
            Assert.Close(PreLevel * e0, ws[0].GetObject("removedJ").GetDouble("input", 0), 1e-3, 0, "pre-pulse removed");
            Assert.Close(R * R * e0, ws[1].GetObject("aloneJ").GetDouble("ghosts", 0), 0.03, 0, "ghost energy");
            Assert.Close(0.0, ws[0].GetObject("aloneJ").GetDouble("ghosts", 0), 0, 1e-6 * e0 * PreLevel, "no ghost in the pre-pulse window");
            Assert.Close(0.0, ws[0].GetDouble("interactionJ", 1), 0, 1e-4 * PreLevel * e0, "no interaction where one source acts");
            Assert.Close(0.0, ws[1].GetDouble("interactionJ", 1), 0, 1e-4 * R * R * e0, "no interaction in the ghost window");
            double cross = PreLevel * R * R * e0;
            Assert.Close(cross, ws[2].GetDouble("interactionJ", 0), 0.1, 0, "ghost of the pre-pulse is an interaction");
            Assert.Close(cross, ws[2].GetObject("removedJ").GetDouble("input", 0), 0.1, 0, "and is removed with either source");
            var sc = v.GetObject("fit").GetObject("scales");
            Assert.Close(1.0, sc.GetDouble("input", 0), 0.01, 0, "fit scale input");
            Assert.Close(1.0, sc.GetDouble("ghosts", 0), 0.01, 0, "fit scale ghosts");
        }

        [Test(Reference = "a synthetic pedestal built as 0.5 x (input alone) + 2 x (ghosts alone) on the clean pulse is explained by NNLS scales 0.5 and 2", Tolerance = "1e-6 relative")]
        public void Decomposition_FitsASyntheticMeasuredPedestalExactly()
        {
            double dg = Delay(), w = 1.0e-12;
            var windows = new[] { new[] { -PreDelay - w, -PreDelay + w }, new[] { dg - w, dg + w } };
            var common = O("windowsS", JsonValue.FromMatrix(windows), "sources", A("input", "ghosts"), "maxPoints", 100000);
            var (r, v) = Decompose(common);
            var o = r.Instruments.First(i => i.Kind == "pedestalDecomposition");
            double[] Arr(string s) => o.Arrays.First(a => a.Name == "pedestalDecomposition_" + s).Data;
            var t = Arr("delayS"); var bas = Arr("baselineW"); var ain = Arr("alone_inputW"); var agh = Arr("alone_ghostsW");
            // the full trace's peak lies outside the windows: use the run's own peak from the field
            var ax = r.Output.TemporalAx(); var ay = r.Output.TemporalAy();
            double peak = Enumerable.Range(0, ax.Length).Max(i => ax[i].Real * ax[i].Real + ax[i].Imaginary * ax[i].Imaginary + ay[i].Real * ay[i].Real + ay[i].Imaginary * ay[i].Imaginary);
            var rel = t.Select((_, i) => (0.5 * (ain[i] - bas[i]) + 2.0 * (agh[i] - bas[i]) + bas[i]) / peak).ToArray();
            var spec = common;
            spec.Set("target", O("timesS", JsonValue.FromArray(t), "relativeIntensities", JsonValue.FromArray(rel)));
            var (_, v2) = Decompose(spec);
            var fit = v2.GetObject("fit");
            Assert.Equal("measured", fit.GetString("target"), "target kind");
            Assert.Close(0.5, fit.GetObject("scales").GetDouble("input", 0), 1e-6, 0, "scale input");
            Assert.Close(2.0, fit.GetObject("scales").GetDouble("ghosts", 0), 1e-6, 0, "scale ghosts");
            Assert.Close(0.0, fit.GetDouble("relativeResidualRms", 1), 0, 1e-6, "residual");
        }

        [Test(Reference = "the first ghost of a plate arrives at 2 n_g d / c: a window around it holds ghost energy (R^2 of the pulse energy, flagged and warned about), a window around the pre-pulse holds none (no flag, no warning)", Tolerance = "exact flags; 3 % on the ghost energy (normal-incidence Fresnel)")]
        public void GhostInsideAWindow_IsFlaggedAndWarnedAbout_OutsideItIsNot()
        {
            double dg = Delay(), w = 1.5e-12;
            var fs = Materials.MaterialLibrary.BuiltIn("FusedSilica");
            double n = fs.IndexAt(W(Lam)), R = Math.Pow((n - 1) / (n + 1), 2);
            var (rIn, vIn) = Decompose(O("windowsS", JsonValue.FromMatrix(new[] { new[] { dg - w, dg + w } }), "sources", A("input", "ghosts")));
            var win = vIn.GetArray("windows")[0].AsObject();
            Assert.True(win.GetBool("ghostInWindow", false), "ghost window is flagged");
            double e0 = Go(Sys(O("id", "w", "type", "plate", "material", "FusedSilica", "thicknessM", Thick)), Spec(Gauss(Lam, 100e-15, 1e-6), O("physics", O("nonlinear", false)))).Output.TotalEnergyJ();
            Assert.Close(R * R * e0, win.GetObject("aloneJ").GetDouble("ghosts", 0), 0.03, 0, "ghost energy in the window");
            Assert.True(rIn.Warnings.Any(m => m.Contains("holds ghost energy") && m.Contains("window 1")), "warning names the window");
            var (rOut, vOut) = Decompose(O("windowsS", JsonValue.FromMatrix(new[] { new[] { -PreDelay - w, -PreDelay + w } }), "sources", A("input", "ghosts")));
            Assert.True(!vOut.GetArray("windows")[0].AsObject().GetBool("ghostInWindow", true), "pre-pulse window is not flagged");
            Assert.True(!rOut.Warnings.Any(m => m.Contains("holds ghost energy")), "no ghost warning outside");
        }

        [Test(Reference = "the fit scale is a ratio of window energies: with no ghost energy in the windows it is 0/0 and is reported as null (n/a) while the input scale stays 1; with the ghost in a window both are 1", Tolerance = "0.01 absolute")]
        public void GhostScale_IsNotAvailable_WhenNoGhostEnergySitsInTheWindows()
        {
            double dg = Delay(), w = 1.5e-12;
            var (r, v) = Decompose(O("windowsS", JsonValue.FromMatrix(new[] { new[] { -PreDelay - w, -PreDelay + w } }), "sources", A("input", "ghosts")));
            var sc = v.GetObject("fit").GetObject("scales");
            Assert.Close(1.0, sc.GetDouble("input", 0), 0.01, 0, "input scale");
            Assert.True(sc["ghosts"].IsNull, "ghost scale is null");
            Assert.True(r.Notes.Any(m => m.Contains("fit scale of \"ghosts\" is n/a")), "note says n/a");
            var (_, v2) = Decompose(O("windowsS", JsonValue.FromMatrix(new[] { new[] { -PreDelay - w, -PreDelay + w }, new[] { dg - w, dg + w } }), "sources", A("input", "ghosts")));
            Assert.Close(1.0, v2.GetObject("fit").GetObject("scales").GetDouble("ghosts", 0), 0.01, 0, "ghost scale with the ghost in a window");
        }

        [Test(Reference = "in a system with no nonlinear element the nonlinear and Raman switches change nothing: their shares are 0 (and raman, which needs nonlinear, takes its marginal path)", Tolerance = "1e-9 of the pre-pulse energy")]
        public void NonlinearAndRamanSources_AreZeroInALinearSystem()
        {
            var sys = Sys(O("id", "w", "type", "plate", "material", "FusedSilica", "thicknessM", Thick, "ghosts", true));
            var pulse = Gauss(Lam, 100e-15, 1e-6);
            pulse.Set("pedestal", A(O("kind", "prePulse", "delayS", PreDelay, "relativeIntensity", PreLevel)));
            double w = 1.5e-12;
            var dec = O("windowsS", JsonValue.FromMatrix(new[] { new[] { -PreDelay - w, -PreDelay + w } }), "sources", A("input", "raman", "nonlinear"));
            var r = Go(sys, Spec(pulse, O("analysis", O("pedestalDecomposition", dec))));
            var win = r.Instruments.First(i => i.Kind == "pedestalDecomposition").Values.GetArray("windows")[0].AsObject();
            double e = win.GetObject("aloneJ").GetDouble("input", 0);
            Assert.True(e > 0, "input energy");
            foreach (var s2 in new[] { "raman", "nonlinear" })
            {
                Assert.Close(0.0, win.GetObject("aloneJ").GetDouble(s2, 1), 0, 1e-9 * e, s2 + " alone");
                Assert.Close(0.0, win.GetObject("removedJ").GetDouble(s2, 1), 0, 1e-9 * e, s2 + " removed");
            }
        }

        [Test(Reference = "leave-one-out alone: the removed shares equal the analytic satellite energies, no interaction is reported and no fit is made", Tolerance = "0.1 %")]
        public void LeaveOneOut_ReportsRemovedSharesOnly()
        {
            double w = 1.5e-12;
            var (r, v) = Decompose(O("windowsS", JsonValue.FromMatrix(new[] { new[] { -PreDelay - w, -PreDelay + w } }), "sources", A("input", "ghosts"), "attribution", "leaveOneOut"));
            var e0 = Go(Sys(O("id", "w", "type", "plate", "material", "FusedSilica", "thicknessM", Thick)), Spec(Gauss(Lam, 100e-15, 1e-6), O("physics", O("nonlinear", false)))).Output.TotalEnergyJ();
            var win = v.GetArray("windows")[0].AsObject();
            Assert.Close(PreLevel * e0, win.GetObject("removedJ").GetDouble("input", 0), 1e-3, 0, "removed input");
            Assert.True(!win.Has("interactionJ") && !win.Has("aloneJ") && !v.Has("fit"), "no alone, interaction or fit");
            Assert.Close(4.0, v.GetDouble("runs", 0), 0, 0, "runs: full, clean and one per source");
        }

        [Test(Reference = "a source that is not in the system is reported absent and costs no run; the hitran switch keeps the state of the air", Tolerance = "exact")]
        public void SwitchOff_EditsOnlyWhatTheSourceIs()
        {
            var sys = O("elements", A(O("id", "g", "type", "gap", "lengthM", 1.0, "air", O("kind", "hitran", "humidity", 0.4, "temperatureC", 25.0, "species", O("H2O", true)))),
                        "environment", O("air", O("kind", "hitran", "humidity", 0.4, "applyToGaps", true, "rangeCm1", new[] { 6500.0, 14000.0 })));
            var run = O("pulse", O("pedestal", A(O("kind", "prePulse", "delayS", 1e-12, "relativeIntensity", 1e-3))), "physics", O("raman", false));
            Assert.True(PedestalDecomposition.IsPresent("hitran", sys, run), "hitran present");
            Assert.True(PedestalDecomposition.IsPresent("input", sys, run), "input present");
            Assert.True(!PedestalDecomposition.IsPresent("ghosts", sys, run), "ghosts absent");
            Assert.True(!PedestalDecomposition.IsPresent("raman", sys, run), "raman off in the run");
            PedestalDecomposition.SwitchOff("hitran", sys, run);
            PedestalDecomposition.SwitchOff("input", sys, run);
            PedestalDecomposition.SwitchOff("nonlinear", sys, run);
            var gap = sys.GetArray("elements")[0].AsObject().GetObject("air");
            Assert.True(!gap.Has("kind") && !gap.Has("species") && gap.GetDouble("humidity", 0) == 0.4 && gap.GetDouble("temperatureC", 0) == 25.0, "gap air is Ciddor at the same state");
            var env = sys.GetObject("environment").GetObject("air");
            Assert.True(!env.Has("kind") && env.GetBool("applyToGaps", false) && !env.Has("rangeCm1"), "environment air likewise");
            Assert.True(!run.GetObject("pulse").Has("pedestal") && !run.GetObject("physics").GetBool("nonlinear", true), "input removed, nonlinear off");
            Assert.True(!PedestalDecomposition.IsPresent("hitran", sys, run), "no longer present");
        }

        [Test(Reference = "the `ultrafast run` branch for analysis.pedestalDecomposition (load files, Compiler.Compile, PedestalDecomposition.Run with the compiled registry, WriteAll): a 1e-3 pre-pulse 8 ps ahead of a Gaussian pulse in an empty system is recovered as 1e-3 of the pulse energy in a window around it and 0 in a window elsewhere; summary.json carries the instrument", Tolerance = "0.1 % (energy), exact (zero window)")]
        public void CliBranch_RunsFromFilesAndWritesTheDecomposition()
        {
            string dir = Path.Combine(Path.GetTempPath(), "uf-cli-pedestal-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                var sysO = Sys(O("id", "p", "type", "probe")).ToJson();
                File.WriteAllText(Path.Combine(dir, "s.ufs"), sysO.ToJson(true));
                var pulse = Gauss(Lam, 100e-15, 1e-6);
                pulse.Set("pedestal", A(O("kind", "prePulse", "delayS", PreDelay, "relativeIntensity", PreLevel)));
                double w = 1.5e-12;
                var dec = O("windowsS", JsonValue.FromMatrix(new[] { new[] { -PreDelay - w, -PreDelay + w }, new[] { 5e-12 - w, 5e-12 + w } }), "sources", A("input"));
                var runO = O("format", "ultrafast-run", "version", 2, "pulse", pulse, "physics", O("nonlinear", false), "analysis", O("pedestalDecomposition", dec));
                File.WriteAllText(Path.Combine(dir, "r.json"), runO.ToJson(true));

                var sys = SystemDescription.Load(Path.Combine(dir, "s.ufs"));
                var run = Specs.RunSpec.Load(Path.Combine(dir, "r.json"));
                Assert.True(PedestalDecomposition.Requested(run), "the CLI branch is taken");
                var compiled = Compiler.Compile(sys, run);
                var res = PedestalDecomposition.Run(sys, run, compiled.Registry, null, default);
                res.WriteAll(Path.Combine(dir, "out"));
                Assert.True(File.Exists(Path.Combine(dir, "out", "summary.json")), "summary.json written");
                var summary = JsonValue.ParseFile(Path.Combine(dir, "out", "summary.json")).AsObject();
                Assert.True(summary.ToJson(false).Contains("pedestalDecomposition"), "summary carries the decomposition");
                var wins = res.Instruments.First(i => i.Kind == "pedestalDecomposition").Values.GetArray("windows");
                double e0 = res.Output.TotalEnergyJ();
                Assert.Close(PreLevel * e0, wins[0].AsObject().GetObject("aloneJ").GetDouble("input", 0), 1e-3, 0, "pre-pulse window");
                Assert.Close(0.0, wins[1].AsObject().GetObject("aloneJ").GetDouble("input", 1), 0, 1e-6 * PreLevel * e0, "empty window");
            }
            finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
        }
    }
}
