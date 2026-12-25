// GpuBackend.Rate.cs -- the GPU back-ends take rate-equation gain jobs (WP G5; core: Numerics/RateEquationDevice.cs; kernels: RateKernels.cs).
//
// TryRateJob(job) decides like TryRowFft (G6): the device of the run (compute.device / devices, else the first usable; "auto" skips OpenCL
// CPU devices unless one is named), double precision required (the kernels exist only in the default program: an FP32-only device -- the
// Apple GPU, every Metal device -- declines, also under compute.precision "single"; "mixed" and "single" on an FP64 device run the jobs in
// double, which the element's note says), the "auto" size threshold (job.Work channel-slice steps against compute.gpuMinPoints, default
// 8192), compute.gpuMemoryLimitBytes and the free memory, then one device slot: "auto" does not wait for a busy slot (the job runs on the
// CPU), an explicit back-end waits. A device error returns "<name> failed (...)" and the CPU runs the job.
//
//   public string TryRateJob(RateJob job)        null when done on the device, else why not
//   public IDisposable HoldSlot(int dev)         tests: occupy one slot of a device until disposed
using System;
using System.Linq;
using UltrafastEngine.Numerics;

namespace UltrafastEngine.Plugins.Gpu
{
    public abstract partial class GpuBackend : IRateEquationBackend
    {
        public string TryRateJob(RateJob job)
        {
            if (Unavailable != null) return Unavailable;
            string fp32 = job is CrystalFullPassJob ? " (the Frantz-Nodvik scale needs double precision: log1p / expm1 below FP32 rounding)" : "";
            int dev = SelectDevice(IsAuto);
            if (dev < 0 && fp32 != "" && _devices.Any(d => SingleOnly(d.Index)) && !_devices.Any(d => d.Usable)) return "no device with double precision" + fp32;
            if (dev < 0)
                return _devices.Any(d => SingleOnly(d.Index)) && !_devices.Any(d => d.Usable)
                    ? "no device with double precision (the rate-equation kernels exist in double only)" : "no usable device selected";
            var info = _devices[dev];
            if (!info.DoublePrecision) return "device #" + dev + " " + info.Name + " has no double precision" + (fp32 != "" ? fp32 : " (the rate-equation kernels exist in double only)");
            long work = job.Work;
            if (work < MinPoints(false)) return "small problem (" + work + " channel-slice steps < gpuMinPoints " + MinPoints(false) + ")";
            long needed = job.DeviceBytes;
            var overCap = GpuMemory.OverLimit(needed, ComputeBackends.Settings.GpuMemoryLimitBytes);
            if (overCap != null) return overCap;
            if (!GpuMemory.Fits(needed, FreeBytes(dev))) return "not enough free device memory (" + GpuMemory.Short(needed, FreeBytes(dev)) + ")";
            var gate = Gate(dev);
            if (!gate.Enter(SlotLimit(dev, needed), !IsAuto)) return "all device slots busy";
            try
            {
                var s = StreamFor(Context(dev));
                RateKernels.Run(s, job);
                job.Device = Name + " #" + dev + " (" + info.Name + ")";
                return null;
            }
            catch (GpuException ex) { return Name + " failed (" + ex.Message.Split('\n')[0] + ")"; }
            finally { gate.Exit(); }
        }

        private sealed class SlotHold : IDisposable
        {
            private SlotGate _g; public SlotHold(SlotGate g) { _g = g; }
            public void Dispose() { var g = _g; _g = null; g?.Exit(); }
        }

        /// <summary>Tests: occupy one slot of device <paramref name="dev"/> (waits for a free one) until the result is disposed.</summary>
        public IDisposable HoldSlot(int dev) { var g = Gate(dev); g.Enter(int.MaxValue, true); return new SlotHold(g); }
    }
}
