// StudyOptimizePinTests.cs -- bit-level pin of the optimize study's default solver (Nelder-Mead on the unit box).
//
// Recorded on the study code BEFORE Nelder-Mead moved into the core optimiser library (Optimisation/NelderMead.cs) and the study
// set-up moved into StudyContext: the rows (parameters and outputs, in order), the optimum and the evaluation count must not change.
// The pin runs on the managed FFT (vendor FFT rounding changes between entry points); its fingerprints were re-recorded with it, equal bit
// for bit before and after the Accelerate change of the CPU maths interface.
//   StudyOptimizePinTests   Pin_OptimizeStudy_NelderMeadRowsAndOptimum
using System;
using System.Runtime.InteropServices;
using System.Globalization;
using System.Linq;
using System.Text;
using UltrafastEngine.Engine;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    /// <summary>The optimize study's Nelder-Mead gives the same rows and optimum after the move into the core optimiser library.</summary>
    [TestArea("Studies: optimize pin (bit for bit)")]
    public class StudyOptimizePinTests
    {
        internal static (SystemDescription, Specs.RunSpec) KerrPair()
        {
            var o = O("format", "ultrafast-system", "version", 2, "name", "pair", "materials", O("flat", FlatMaterial(2.5e-20)));
            o.Set("elements", A(O("id", "a", "type", "bulk", "material", "flat", "lengthM", 0.005, "beam", O("kind", "constant", "areaM2", 1e-8)),
                                O("id", "b", "type", "bulk", "material", "flat", "lengthM", 0.01, "beam", O("kind", "constant", "areaM2", 1e-8))));
            var r = O("format", "ultrafast-run", "version", 2, "physics", O("selfSteepening", false, "raman", false));
            r.Set("pulse", O("shape", "gaussian", "centerWavelengthM", 1030e-9, "durationFwhmS", 200e-15, "peakPowerW", 2e6));
            return (SystemDescription.FromJson(o), Specs.RunSpec.FromJson(r));
        }

        internal static string Fingerprint(StudyResult res)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < res.Parameters.Count; i++)
            {
                foreach (var v in res.Parameters[i]) sb.Append(BitConverter.DoubleToInt64Bits(v).ToString("x16")).Append(',');
                foreach (var v in res.Outputs[i]) sb.Append(BitConverter.DoubleToInt64Bits(v).ToString("x16")).Append(',');
                sb.Append(';');
            }
            var opt = res.Analysis.GetObject("optimum");
            foreach (var n in res.ParameterNames) sb.Append(BitConverter.DoubleToInt64Bits(opt.GetDouble(n, double.NaN)).ToString("x16"));
            sb.Append('|').Append(BitConverter.DoubleToInt64Bits(res.Analysis.GetDouble("value", double.NaN)).ToString("x16")).Append('|').Append(res.Analysis.GetInt("evaluations", -1));
            ulong h = 14695981039346656037UL;
            foreach (char c in sb.ToString()) { h ^= c; h *= 1099511628211UL; }
            return h.ToString("x16");
        }

        [Test(Category = "study", Reference = "rows and optimum recorded before Nelder-Mead moved into the core optimiser library", Tolerance = "bit for bit")]
        public void Pin_OptimizeStudy_NelderMeadRowsAndOptimum()
        {
            if (!(RuntimeInformation.IsOSPlatform(OSPlatform.OSX) && RuntimeInformation.ProcessArchitecture == Architecture.Arm64))
                Assert.Skip("the bit fingerprints were recorded on macOS arm64; other platforms round differently");
            using var managed = new ManagedFftScope();
            var (s, r) = KerrPair();
            foreach (var (label, expected, parallel, goal) in new[] { ("target 2-D", "5083c6f363e4accd", 1, "target"), ("target 2-D parallel", "5083c6f363e4accd", 3, "target"), ("max 2-D", "566c6005c43d18a1", 2, "max") })
            {
                var spec = Studies.Run(s, r, StudySpec.FromJson(O("mode", "optimize", "parallel", parallel,
                    "parameters", A(O("path", "element:b/lengthM", "min", 0.001, "max", 0.05), O("path", "element:a/lengthM", "min", 0.001, "max", 0.02, "nominal", 0.004)),
                    "outputs", A("record:b/BIntegralRad", "pulse:end/fwhmS"),
                    "objective", O("output", "pulse:end/fwhmS", "goal", goal, "target", 199.9e-15, "maxEvaluations", 40))));
                string fp = Fingerprint(spec);
                Console.WriteLine("PIN " + label + " " + fp + " evaluations " + spec.Analysis.GetInt("evaluations", -1) + " rows " + spec.Evaluations + " value " + spec.Analysis.GetDouble("value", double.NaN).ToString("R", CultureInfo.InvariantCulture));
                Assert.True(fp == expected, label + ": fingerprint " + fp + " (pinned " + expected + ")");
            }
        }
    }
}
