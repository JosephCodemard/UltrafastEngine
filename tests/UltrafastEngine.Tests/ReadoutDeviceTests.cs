using System;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Numerics;
using UltrafastEngine.Plugins.Gpu;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    /// <summary>
    /// WP G6: FROG, d-scan and cross-correlator read-outs as batched transforms on the device (BatchTransforms, GpuBackend.TryRowFft), with
    /// the CPU as the fall-back. Reference: the CPU read-out of the same run (the device runs the same FFT algorithm: equal to 1e-9).
    /// Run on PoCL when there is no GPU; skipped when no OpenCL / CUDA device with double precision is found.
    /// </summary>
    [TestArea("Instrument read-outs on the device (FROG, d-scan, cross-correlator)")]
    public class ReadoutDeviceTests
    {
        private static GpuBackend Device()
        {
            foreach (GpuBackend b in new GpuBackend[] { GpuPlugin.Cuda, GpuPlugin.OpenCl })
                if (b.Unavailable == null && b.Devices.Any(d => d.Usable)) return b;
            Assert.Skip("no CUDA or OpenCL device with double precision (" + GpuPlugin.OpenCl.Unavailable + ")");
            return null;
        }

        private static RunResult Read(JsonObject compute, params JsonObject[] instruments)
        {
            var sys = Sys(O("id", "g", "type", "gap", "lengthM", 0.01));
            return Go(sys, Spec(Gauss(1030e-9, 80e-15, 1e-6), O("compute", compute, "instruments", new JsonArray(instruments))));
        }

        private static double[] Arr(RunResult r, string name, string suffix) => r.Instruments.First(i => i.Name == name).Arrays.First(a => a.Name == name + "_" + suffix).Data;

        private static double MaxRel(double[] a, double[] b)
        {
            Assert.True(a.Length == b.Length, "equal lengths");
            double m = b.Max(Math.Abs), e = 0;
            for (int i = 0; i < a.Length; i++) e = Math.Max(e, Math.Abs(a[i] - b[i]));
            return e / m;
        }

        private static JsonObject[] Instruments() => new[]
        {
            O("kind", "frog", "name", "shg", "points", 128),
            O("kind", "frog", "name", "pg", "type", "pg", "points", 128),
            O("kind", "dscan", "name", "ds", "steps", 21, "insertionM", new[] { -1e-3, 1e-3 }),
            O("kind", "crossCorrelator", "name", "xc", "noise", false, "points", 801, "rangeS", new[] { -2e-12, 2e-12 }),
        };

        [Test(Category = "gpu", Reference = "G6: device read-outs equal the CPU read-outs", Tolerance = "1e-9")]
        public void Traces_OnTheDevice_EqualTheCpu()
        {
            var b = Device();
            var cpu = Read(O("backend", "cpu"), Instruments());
            long before = BatchTransforms.DeviceCalls;
            var dev = Read(O("backend", b.Name, "gpuMinPoints", 1), Instruments());
            Assert.True(BatchTransforms.DeviceCalls - before >= 4, "the read-outs ran on the device (" + (BatchTransforms.DeviceCalls - before) + " batched calls; last reason: " + BatchTransforms.LastReason + ")");
            foreach (var (name, suffix) in new[] { ("shg", "trace"), ("pg", "trace"), ("ds", "trace"), ("ds", "fwhm_s"), ("xc", "signal") })
            {
                var c = Arr(cpu, name, suffix); var d = Arr(dev, name, suffix);
                Assert.True(c.Length > 10, name + " has data");
                Assert.True(MaxRel(d, c) < 1e-9, name + "." + suffix + " device vs CPU: " + MaxRel(d, c).ToString("G3"));
            }
        }

        [Test(Category = "gpu", Reference = "G6: the transform of a row of known spectrum; Parseval", Tolerance = "1e-9")]
        public void BatchTransforms_RowsMatchSpectralTransform_AndRoundTrip()
        {
            var b = Device();
            int rows = 7, n = 256; var rnd = new Random(3);
            var data = new Complex[rows * n];
            for (int i = 0; i < data.Length; i++) data[i] = new Complex(rnd.NextDouble() - 0.5, rnd.NextDouble() - 0.5);
            var want = new Complex[rows * n];
            for (int r = 0; r < rows; r++) Array.Copy(SpectralTransform.TimeToFreq(data.Skip(r * n).Take(n).ToArray()), 0, want, r * n, n);
            var prevB = ComputeBackends.Current; var prevS = ComputeBackends.Settings;
            try
            {
                ComputeBackends.Current = b; ComputeBackends.Settings = new ComputeSettings { GpuMinPoints = 1 };
                var got = (Complex[])data.Clone();
                long before = BatchTransforms.DeviceCalls;
                BatchTransforms.TimeToFreqRows(got, rows, n);
                Assert.True(BatchTransforms.DeviceCalls == before + 1, "ran on the device: " + BatchTransforms.LastReason);
                double e = 0, m = want.Max(z => z.Magnitude);
                for (int i = 0; i < got.Length; i++) e = Math.Max(e, (got[i] - want[i]).Magnitude);
                Assert.True(e / m < 1e-9, "forward rows equal SpectralTransform: " + e / m);
                BatchTransforms.FreqToTimeRows(got, rows, n);
                e = 0; for (int i = 0; i < got.Length; i++) e = Math.Max(e, (got[i] - data[i]).Magnitude);
                Assert.True(e < 1e-12, "round trip: " + e);
            }
            finally { ComputeBackends.Current = prevB; ComputeBackends.Settings = prevS; }
        }

        [Test(Category = "gpu", Reference = "G6: the fall-back to the CPU gives the same output")]
        public void Fallback_SmallProblem_RunsOnTheCpu_WithTheSameOutput()
        {
            var b = Device();
            var cpu = Read(O("backend", "cpu"), Instruments());
            // a small problem under "auto"-style thresholds: gpuMinPoints above every read-out size
            long c0 = BatchTransforms.CpuCalls, d0 = BatchTransforms.DeviceCalls;
            var small = Read(O("backend", b.Name, "gpuMinPoints", 1 << 30), Instruments());
            Assert.True(BatchTransforms.DeviceCalls == d0 && BatchTransforms.CpuCalls > c0, "below gpuMinPoints nothing runs on the device");
            Assert.True(BatchTransforms.LastReason.Contains("small problem"), "reason: " + BatchTransforms.LastReason);
            Assert.True(MaxRel(Arr(small, "shg", "trace"), Arr(cpu, "shg", "trace")) == 0, "CPU fall-back is bitwise the CPU read-out");
            Assert.True(MaxRel(Arr(small, "xc", "signal"), Arr(cpu, "xc", "signal")) == 0, "cross-correlator likewise");
        }

        /// <summary>Takes (and later gives back) every slot of every usable device of every back-end: the slot gate is private, so the test
        /// enters it through reflection exactly as a running propagation would.</summary>
        private sealed class SlotHolder : IDisposable
        {
            private readonly System.Collections.Generic.List<(object gate, System.Reflection.MethodInfo exit)> _held = new System.Collections.Generic.List<(object, System.Reflection.MethodInfo)>();
            public SlotHolder(int limit)
            {
                foreach (GpuBackend b in new GpuBackend[] { GpuPlugin.Cuda, GpuPlugin.OpenCl })
                {
                    if (b.Unavailable != null) continue;
                    var gateM = typeof(GpuBackend).GetMethod("Gate", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                    foreach (var d in b.Devices.Where(x => x.Usable))
                    {
                        var gate = gateM.Invoke(b, new object[] { d.Index });
                        var enter = gate.GetType().GetMethod("Enter"); var exit = gate.GetType().GetMethod("Exit");
                        for (int i = 0; i < limit; i++) { Assert.True((bool)enter.Invoke(gate, new object[] { limit, false }), "slot taken"); _held.Add((gate, exit)); }
                    }
                }
            }
            public void Dispose() { foreach (var (g, e) in _held) e.Invoke(g, null); _held.Clear(); }
        }

        [Test(Category = "gpu", Reference = "G6: with every device slot busy an explicit back-end waits for a slot (no loss, no CPU fall-back), and \"auto\" (when it selects a device: a real GPU, not PoCL) runs the batched transforms on the CPU with the reason \"all device slots busy\" and the CPU's bitwise output")]
        public void BusySlots_ExplicitWaits_AutoFallsBackToTheCpu()
        {
            var b = Device();
            var cpu = Read(O("backend", "cpu"), Instruments());
            // explicit back-end: the transform waits until the slot is given back, then runs on the device
            var explicitB = O("backend", b.Name, "gpuMinPoints", 1, "deviceSlots", 1);
            RunResult waited; long d0 = BatchTransforms.DeviceCalls;
            var holder = new SlotHolder(1);
            var task = System.Threading.Tasks.Task.Run(() => Read(explicitB, Instruments()));
            Assert.False(task.Wait(1500), "all slots busy: the explicit back-end waits");
            holder.Dispose();
            Assert.True(task.Wait(60000), "the slot was given back: the read-out finishes");
            waited = task.Result;
            Assert.True(BatchTransforms.DeviceCalls > d0, "the waiting transforms then ran on the device");
            Assert.True(MaxRel(Arr(waited, "shg", "trace"), Arr(cpu, "shg", "trace")) < 1e-9, "result as the CPU's to 1e-9");
            // auto: only where it selects a device (PoCL is a CPU device and is not chosen by auto)
            var auto = O("backend", "auto", "gpuMinPoints", 1, "deviceSlots", 1);
            d0 = BatchTransforms.DeviceCalls;
            Read(auto, Instruments());
            if (BatchTransforms.DeviceCalls == d0) { Console.WriteLine("    auto selects no device here (" + BatchTransforms.LastReason + "): the auto fall-back part is skipped"); return; }
            RunResult busy; long c0;
            using (new SlotHolder(1))
            {
                c0 = BatchTransforms.CpuCalls; d0 = BatchTransforms.DeviceCalls;
                busy = Read(auto, Instruments());
                Assert.True(BatchTransforms.DeviceCalls == d0 && BatchTransforms.CpuCalls > c0, "all slots busy: nothing runs on the device");
                Assert.True(BatchTransforms.LastReason.Contains("all device slots busy"), "reason: " + BatchTransforms.LastReason);
            }
            Assert.True(MaxRel(Arr(busy, "shg", "trace"), Arr(cpu, "shg", "trace")) == 0, "FROG fall-back is bitwise the CPU read-out");
            Assert.True(MaxRel(Arr(busy, "xc", "signal"), Arr(cpu, "xc", "signal")) == 0, "cross-correlator likewise");
            Assert.True(MaxRel(Arr(busy, "ds", "trace"), Arr(cpu, "ds", "trace")) == 0, "d-scan likewise");
        }

        [Test(Category = "gpu", Reference = "G6: no device back-end: the read-out runs on the CPU and says why")]
        public void CpuBackend_RunsReadoutsOnTheCpu()
        {
            long d0 = BatchTransforms.DeviceCalls;
            Read(O("backend", "cpu"), Instruments());
            Assert.True(BatchTransforms.DeviceCalls == d0, "cpu back-end never uses a device");
            Assert.True(BatchTransforms.LastReason != null && BatchTransforms.LastReason.Contains("cpu"), "reason: " + BatchTransforms.LastReason);
        }
    }
}
