using System;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Plugins.Fitting;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Specs;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    /// <summary>WP K1: a plugin transform on every pass of a multipass cell equals the tabulated mirror coating and costs about the same
    /// (the transfer of identical "sameAs" copies is evaluated once per grid); the fitting plugin can be compiled into the NativeAOT
    /// library (docs/plugins/fitting.md#speed-in-multipass-cells).</summary>
    [TestArea("Fitting plugin: transforms in the native library and in multipass cells")]
    public class TransformSpeedTests
    {
        private const double Lam = 1030e-9;
        private const double GddFs2 = -40;

        /// <summary>Wavelengths (m) of the knots / table rows: wide enough to cover the whole frequency grid.</summary>
        private static double[] Knots() => Enumerable.Range(0, 401).Select(i => 400e-9 + i * 9e-9).ToArray();
        private static double[] PhaseAt(double[] lam) => lam.Select(l => 0.5 * GddFs2 * 1e-30 * Math.Pow(2 * Math.PI * 2.99792458e8 * (1 / l - 1 / Lam), 2)).ToArray();

        private static JsonObject Mirror(string id, string sameAs)
        {
            if (sameAs != null) return O("id", id, "sameAs", sameAs);
            var lam = Knots();
            return O("id", id, "type", "mirror", "aoiDeg", 0.0, "coating",
                O("kind", "table", "wavelengthsM", lam, "R", lam.Select(_ => 0.99).ToArray(), "phaseR", PhaseAt(lam)));
        }

        private static JsonObject Transform(string id, string sameAs)
        {
            if (sameAs != null) return O("id", id, "sameAs", sameAs);
            var lam = Knots();
            var o = O("id", id, "type", "transform");
            o.Set("operators", new JsonArray(new JsonValue[]
            {
                O("kind", "spectralAmplitude", "shape", "gaussian", "fwhmNm", 1e9, "peak", 0.99),
                O("kind", "spectralPhase", "knots", O("wavelengthsM", lam, "phaseRad", PhaseAt(lam)))
            }));
            return o;
        }

        private static (RunResult R, double Seconds) Cell(Func<string, string, JsonObject> make, int passes)
        {
            var els = Enumerable.Range(0, passes).Select(i => make("m" + i, i == 0 ? null : "m0")).ToArray();
            var spec = Spec(Gauss(Lam, 60e-15, 1e-6), O("grid", O("auto", false, "n", 8192, "windowS", 4e-12)));
            var sw = Stopwatch.StartNew();
            var r = Go(Sys(els), spec);
            return (r, sw.Elapsed.TotalSeconds);
        }

        [Test(Category = "transform", Reference = "a flat-amplitude, spline-phase transform and a table coating with the same knots are the same linear mirror (a quadratic phase is reproduced by both cubic splines far from the ends, power R = 0.99)", Tolerance = "1e-6")]
        public void Transform_OnEveryPassOf46PassCell_EqualsTheTableCoating()
        {
            const int passes = 46;
            Cell(Transform, 2); Cell(Mirror, 2);   // warm up the JIT
            var (a, ta) = Cell(Transform, passes);
            var (b, tb) = Cell(Mirror, passes);
            double m = b.Output.Ax.Max(z => z.Magnitude), d = 0;
            for (int i = 0; i < b.Output.Ax.Length; i++) d = Math.Max(d, (a.Output.Ax[i] - b.Output.Ax[i]).Magnitude);
            Assert.Less(d / m, 1e-6, "field difference relative to the peak");
            Assert.Close(b.Output.TotalEnergyJ(), a.Output.TotalEnergyJ(), 1e-9, 0, "energy");
            Console.WriteLine("  46 passes: transform " + ta.ToString("F3") + " s, table coating " + tb.ToString("F3") + " s");
            Assert.Less(ta, 2 * tb + 0.05, "the transform run takes at most twice the table-coating run");
        }

        [Test(Category = "transform", Reference = "identical sameAs copies share one transfer evaluation per grid")]
        public void SameAsCopies_EvaluateTheTransferOncePerGrid()
        {
            TransformTerm.EvaluationCount = 0;
            Cell(Transform, 46);
            Assert.Equal(1, TransformTerm.EvaluationCount, "transfer evaluations in a 46-pass run");
        }

        [Test(Category = "transform", Reference = "a changed parameter is not served from the cache")]
        public void DifferentParameters_AreNotSharedThroughTheCache()
        {
            var pulse = Gauss(Lam, 60e-15, 1e-6);
            RunResult Run(double gdd)
            {
                var t = O("id", "t", "type", "transform"); t.Set("operators", new JsonArray(new JsonValue[] { O("kind", "spectralPhase", "gddFs2", gdd) }));
                return Go(Sys(t), Spec(pulse, O("grid", O("auto", false, "n", 4096, "windowS", 4e-12))));
            }
            var a = Run(500.0); var b = Run(1500.0);
            double d = 0; for (int i = 0; i < a.Output.Ax.Length; i++) d = Math.Max(d, (a.Output.Ax[i] - b.Output.Ax[i]).Magnitude);
            Assert.Greater(d, 1e-6 * a.Output.Ax.Max(z => z.Magnitude), "different GDD, different pulse");
        }

        [Test(Category = "transform", Reference = "NativeAOT library registration: the plugin is registered in-process with no plugin folder")]
        public void FittingPlugin_RegistersStatically()
        {
            FittingPlugin.RegisterStatic();
            Assert.True(UltrafastEngine.Plugins.PluginManager.Has("fitting"), "fitting plugin registered");
        }
    }
}
