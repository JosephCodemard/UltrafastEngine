using System;
using System.Collections.Generic;
using System.Linq;
using UltrafastEngine.Engine;
using UltrafastEngine.Models;
using UltrafastEngine.Serialization;
using UltrafastEngine.Specs;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    /// <summary>Optional resource limits of the compute settings (compute.threads, memoryLimitBytes, gpuMemoryLimitBytes, gpuUtilisation) that need no
    /// device: study parallel capped by threads and by the memory estimate, the refusal of a run above the memory limit, and option validation.
    /// The device limits are in GpuTests. docs/reference/speed.md (limiting resources), docs/reference/memory.md.</summary>
    [TestArea("Resource limits (threads, memory, GPU caps)")]
    public class ResourceLimitTests
    {
        private const double Lam = 1030e-9;
        private static UltrafastEngine.Systems.SystemDescription System1() => Sys(O("id", "g", "type", "gap", "lengthM", 0.01, "material", "FusedSilica"));
        private static RunSpec Run(JsonObject compute) => Spec(Gauss(Lam, 100e-15, 1e-6), O("grid", O("auto", false, "n", 2048, "windowS", 10e-12), "compute", compute));
        private static StudySpec Scan(int parallel) => StudySpec.FromJson(O("mode", "scan", "parallel", parallel,
            "parameters", A(O("path", "pulse/energyJ", "values", new[] { 1e-6, 2e-6, 4e-6, 8e-6 })), "outputs", A("pulse:end/energyJ")));

        [Test(Reference = "definition: parallel = min(parallel, threads) when threads > 0; no limit leaves it unchanged", Tolerance = "exact")]
        public void LimitParallel_ThreadsCapParallel_AndNoLimitChangesNothing()
        {
            var n = new List<string>();
            Assert.Equal(4, Studies.LimitParallel(4, 0, 0, 1 << 30, n), "no limits");
            Assert.Equal(0, n.Count, "no note without a limit");
            Assert.Equal(2, Studies.LimitParallel(4, 2, 0, 0, n), "threads 2 caps parallel 4");
            Assert.True(n.Count == 1 && n[0].Contains("compute.threads"), "the note names the option: " + string.Join("|", n));
            Assert.Equal(3, Studies.LimitParallel(3, 8, 0, 0, new List<string>()), "threads above parallel changes nothing");
            Assert.Equal(1, Studies.LimitParallel(0, 0, 0, 0, new List<string>()), "parallel is at least 1");
        }

        [Test(Reference = "definition: parallel x estimated bytes per run <= memoryLimitBytes; a run above the limit alone is the compiler's refusal", Tolerance = "exact")]
        public void LimitParallel_MemoryEstimateTimesParallel_IsKeptUnderTheLimit()
        {
            var n = new List<string>();
            Assert.Equal(2, Studies.LimitParallel(8, 0, 250, 100, n), "250 / 100 = 2 runs at once");
            Assert.True(n.Count == 1 && n[0].Contains("compute.memoryLimitBytes"), "the note names the option: " + string.Join("|", n));
            Assert.Equal(1, Studies.LimitParallel(8, 0, 50, 100, new List<string>()), "never below 1");
            Assert.Equal(8, Studies.LimitParallel(8, 0, 800, 100, new List<string>()), "exactly fitting");
            Assert.Equal(8, Studies.LimitParallel(8, 0, 800, 0, new List<string>()), "estimate unknown: unchanged");
        }

        [Test(Reference = "a study with compute.threads 2 and parallel 4 runs 2 points at once, with the same outputs as an unlimited study", Tolerance = "exact")]
        public void Study_ThreadsCapParallel_AndTheOutputsAreUnchanged()
        {
            var sys = System1();
            var free = Studies.Run(sys, Run(O()), Scan(4));
            Assert.False(free.Notes.Any(x => x.Contains("study parallel")), "no limit, no note");
            var cap = Studies.Run(sys, Run(O("threads", 2)), Scan(4));
            Assert.True(cap.Notes.Any(x => x.Contains("study parallel 4 reduced to 2")), "the cap is noted: " + string.Join("|", cap.Notes));
            for (int i = 0; i < free.Outputs.Count; i++) Assert.True(free.Outputs[i][0] == cap.Outputs[i][0], "same value at point " + i);
        }

        [Test(Reference = "memoryLimitBytes between one and two runs: study parallel 4 is reduced to 1 with a note, not refused", Tolerance = "exact")]
        public void Study_MemoryLimit_ReducesParallelInsteadOfFailing()
        {
            var sys = System1();
            long one = Compiler.Compile(sys, Run(O())).Memory.TotalBytes;
            var res = Studies.Run(sys, Run(O("memoryLimitBytes", one * 1.5)), Scan(4));
            Assert.True(res.Notes.Any(x => x.Contains("study parallel 4 reduced to 1") && x.Contains("compute.memoryLimitBytes")), string.Join("|", res.Notes));
            Assert.Equal(4, res.Evaluations, "every point was evaluated");
            Assert.True(res.Errors.All(e => e == null), "no point failed");
        }

        [Test(Reference = "compute.memoryLimitBytes below one run's estimate refuses the study (the nominal run is refused before it starts)", Tolerance = "exact")]
        public void Study_MemoryLimitBelowOneRun_IsRefused()
        {
            var sys = System1();
            string msg = null;
            try { Studies.Run(sys, Run(O("memoryLimitBytes", 1e4)), Scan(2)); } catch (ModelException e) { msg = e.Message; }
            Assert.True(msg != null && msg.Contains("compute.memoryLimitBytes"), "refused with the option named: " + msg);
        }

        [Test(Reference = "option validation: gpuUtilisation in [0, 1], gpuMemoryLimitBytes >= 0; defaults mean no limit", Tolerance = "exact")]
        public void GpuLimitOptions_AreValidated_AndDefaultToNoLimit()
        {
            var none = Run(O());
            Assert.Equal(0L, none.GpuMemoryLimitBytes, "default: no memory cap");
            Assert.Equal(0.0, none.GpuUtilisation, "default: no duty-cycle cap");
            var set = Run(O("gpuMemoryLimitBytes", 2e9, "gpuUtilisation", 0.25));
            Assert.Equal(2000000000L, set.GpuMemoryLimitBytes, "memory cap parsed");
            Assert.Equal(0.25, set.GpuUtilisation, "utilisation parsed");
            foreach (var bad in new[] { O("gpuUtilisation", 1.5), O("gpuUtilisation", -0.1), O("gpuMemoryLimitBytes", -1) })
            {
                string msg = null;
                try { Run(bad); } catch (Exception e) { msg = e.Message; }
                Assert.True(msg != null && msg.Contains("compute.gpu"), "rejected with the option named: " + msg);
            }
        }

        [Test(Reference = "the CLI overrides (ComputeBackends.Override*) replace the run spec's compute limits", Tolerance = "exact")]
        public void CliOverrides_ReplaceTheSpecLimits()
        {
            try
            {
                UltrafastEngine.Numerics.ComputeBackends.OverrideThreads = 3;
                UltrafastEngine.Numerics.ComputeBackends.OverrideMemoryLimitBytes = 123456789;
                UltrafastEngine.Numerics.ComputeBackends.OverrideGpuMemoryLimitBytes = 987654321;
                UltrafastEngine.Numerics.ComputeBackends.OverrideGpuUtilisation = 0.5;
                var r = Run(O("threads", 8, "memoryLimitBytes", 1e12));
                Assert.Equal(3, r.Threads, "threads"); Assert.Equal(123456789L, r.MemoryLimitBytes, "memory"); Assert.Equal(987654321L, r.GpuMemoryLimitBytes, "gpu memory"); Assert.Equal(0.5, r.GpuUtilisation, "utilisation");
            }
            finally
            {
                UltrafastEngine.Numerics.ComputeBackends.OverrideThreads = 0; UltrafastEngine.Numerics.ComputeBackends.OverrideMemoryLimitBytes = 0;
                UltrafastEngine.Numerics.ComputeBackends.OverrideGpuMemoryLimitBytes = 0; UltrafastEngine.Numerics.ComputeBackends.OverrideGpuUtilisation = 0;
            }
        }
    }
}
