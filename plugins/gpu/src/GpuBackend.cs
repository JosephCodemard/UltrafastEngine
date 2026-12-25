using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Serialization;
using UltrafastEngine.Transverse;

namespace UltrafastEngine.Plugins.Gpu
{
    /// <summary>
    /// Shared logic of the "cuda" and "opencl" back-ends: device discovery (lazy, once), one context per device
    /// (kernels compiled on first use), one stream per (device, thread) so concurrent runs overlap, the decision which
    /// problems go to the device, and a fall-back to the CPU with a note if the device fails.
    /// </summary>
    public abstract partial class GpuBackend : IEnsembleBackend, IBatchTransformBackend
    {
        public abstract string Name { get; }
        public abstract int Priority { get; }
        public string Description => Name + " (" + (Unavailable ?? string.Join("; ", Devices.Where(d => d.Usable).Select(d => "#" + d.Index + " " + d.Name))) + ")";

        /// <summary>Default smallest problem the "auto" back-end sends to this device (complex samples per state).</summary>
        public const int DefaultMinPoints1D = 8192, DefaultMinPointsSpatial = 32768;

        private readonly object _lock = new object();
        private bool _discovered;
        private string _unavailable;
        private List<ComputeDeviceInfo> _devices = new List<ComputeDeviceInfo>();
        private readonly Dictionary<int, GpuContext> _contexts = new Dictionary<int, GpuContext>();
        private readonly Dictionary<int, string> _failed = new Dictionary<int, string>();
        [ThreadStatic] private static Dictionary<GpuContext, GpuStream> _streams;

        /// <summary>Find the runtime and the devices; return why nothing is usable, or null.</summary>
        protected abstract string Discover(List<ComputeDeviceInfo> devices, List<string> notes);
        /// <summary>Create the context of device <paramref name="index"/> (compiles the kernels).</summary>
        protected abstract GpuContext CreateContext(int index);
        /// <summary>True when "auto" may pick this device (OpenCL CPU devices are excluded).</summary>
        protected virtual bool AutoEligible(int index) => true;
        /// <summary>True when transforms of any even length run on the device (a vendor FFT such as cuFFT was found).</summary>
        protected virtual bool HasVendorFft => false;
        /// <summary>True when device <paramref name="index"/> has no double precision but runs the single-precision program
        /// (an OpenCL GPU such as Apple's): used only with compute.precision "single".</summary>
        protected virtual bool SingleOnly(int index) => false;

        /// <summary>True when device <paramref name="index"/> can run compute.precision "single": it has double precision (usable), or
        /// it is a single-precision-only device that runs the single-precision program.</summary>
        public bool SingleCapable(int index) { EnsureDiscovered(); return index >= 0 && index < _devices.Count && (_devices[index].Usable || SingleOnly(index)); }

        private static bool SingleRun => ComputeBackends.Settings?.Single == true;
        /// <summary>Whether device <paramref name="index"/> can take the current run (its precision included).</summary>
        private bool UsableNow(int index) => _devices[index].Usable || (SingleRun && SingleOnly(index));

        public List<string> RuntimeNotes { get; } = new List<string>();

        private void EnsureDiscovered()
        {
            if (_discovered) return;
            lock (_lock)
            {
                if (_discovered) return;
                var d = new List<ComputeDeviceInfo>();
                try { _unavailable = Discover(d, RuntimeNotes); }
                catch (Exception ex) { _unavailable = Name + " discovery failed: " + ex.Message; }
                _devices = d;
                if (_unavailable == null && !d.Any(x => x.Usable) && !d.Any(x => SingleOnly(x.Index))) _unavailable = "no usable " + Name + " device (double precision is required)";
                _discovered = true;
            }
        }

        public IReadOnlyList<ComputeDeviceInfo> Devices { get { EnsureDiscovered(); return _devices; } }
        public string Unavailable { get { EnsureDiscovered(); return _unavailable; } }

        /// <summary>The device a run uses: the first of <see cref="SelectDevices"/>, or -1.</summary>
        protected int SelectDevice(bool auto) { var l = SelectDevices(auto); return l.Count > 0 ? l[0] : -1; }

        /// <summary>The devices a run may use. With "compute.devices" the usable ones of that list in its order (an index may appear twice: that device
        /// then takes two parts of a study ensemble on separate streams); else "compute.device" if set (must be usable), else the first usable
        /// (for "auto": the first eligible). Empty when nothing is usable.</summary>
        protected List<int> SelectDevices(bool auto)
        {
            var r = new List<int>();
            if (Unavailable != null) return r;
            var set = ComputeBackends.Settings;
            if (set.Devices != null && set.Devices.Length > 0)
            {
                foreach (int w in set.Devices) if (w >= 0 && w < _devices.Count && UsableNow(w) && !_failed.ContainsKey(w)) r.Add(w);
                return r;
            }
            int want = set.Device;
            if (want >= 0) { if (want < _devices.Count && UsableNow(want) && !_failed.ContainsKey(want)) r.Add(want); return r; }
            foreach (var d in _devices) if (UsableNow(d.Index) && !_failed.ContainsKey(d.Index) && (!auto || AutoEligible(d.Index))) { r.Add(d.Index); break; }
            return r;
        }

        public GpuContext Context(int index)
        {
            lock (_lock)
            {
                if (_contexts.TryGetValue(index, out var c)) return c;
                if (_failed.TryGetValue(index, out var why)) throw new GpuException(why);
                try { c = CreateContext(index); }
                catch (Exception ex) { _failed[index] = Name + " device #" + index + ": " + ex.Message; throw new GpuException(_failed[index]); }
                _contexts[index] = c;
                return c;
            }
        }

        /// <summary>Disposes the device contexts (compiled extra programs) and forgets them; the next use creates them again.</summary>
        public void ReleaseContexts()
        {
            lock (_lock) { foreach (var c in _contexts.Values) { try { c.Dispose(); } catch (GpuException) { } } _contexts.Clear(); }
        }

        /// <summary>The calling thread's stream on a context (created on first use).</summary>
        public static GpuStream StreamFor(GpuContext c)
        {
            var d = _streams ?? (_streams = new Dictionary<GpuContext, GpuStream>());
            if (!d.TryGetValue(c, out var s)) { s = c.CreateStream(); d[c] = s; }
            return s;
        }

        private static bool IsAuto => ComputeBackends.Current is AutoBackend;

        /// <summary>Why "auto" keeps a 1-D element with a plasma on the CPU (an explicit back-end still runs it on the device).</summary>
        /// <summary>The number of transverse points from which "auto" runs a spatial plasma with extensions on a device.</summary>
        internal const int AutoMinScanPoints = 256;

        private const string SequentialScanReason = "a 1-D density history is one sequential scan, 22x slower on a GPU work item than on a CPU core (measured, Apple M3, 32768 samples); name the back-end to run it there";

        /// <summary>Why "auto" keeps a carrier-resolved element with a plasma on the CPU (an explicit back-end runs the fields on the device
        /// and the plasma on the host). Measured on an Apple M3, single precision, 32768 field points, 1 mm silica with Keldysh: CPU 9.3 s,
        /// Metal 7.0 s (1.3 times), OpenCL 8.0 s (1.15 times); double precision is not measured on any GPU.</summary>
        private const string CarrierPlasmaAutoReason = "a carrier-resolved plasma is evaluated on the host, so a device gains little (1.3 times with Metal, 1.15 with OpenCL on an Apple M3 in single precision, 32768 field points) and is not measured in double precision; name the back-end to run it there";

        private static int MinPoints(bool spatial)
        {
            int set = ComputeBackends.Settings.GpuMinPoints;
            if (set > 0) return set;
            if (!IsAuto) return 0;
            return spatial ? DefaultMinPointsSpatial : DefaultMinPoints1D;
        }

        /// <summary>Free memory of a device in bytes: the driver's figure once the device is in use (CUDA: cuMemGetInfo), else its total; -1 when unknown.</summary>
        public long FreeBytes(int dev)
        {
            var fake = GpuMemory.FreeOverride?.Invoke(dev); if (fake.HasValue) return fake.Value;
            GpuContext ctx; lock (_lock) _contexts.TryGetValue(dev, out ctx);
            if (ctx != null) { try { return ctx.FreeMemoryBytes(); } catch (GpuException) { } }
            return _devices[dev].MemoryBytes > 0 ? _devices[dev].MemoryBytes : -1;
        }

        public long TotalBytes(int dev) => GpuMemory.TotalOverride?.Invoke(dev) ?? _devices[dev].MemoryBytes;

        /// <summary>Device memory a problem needs (0 when unknown).</summary>
        private static long NeededBytes(IPropagationProblem p)
        {
            if (p is EnvelopeProblem ep && ep.DeviceSpec() != null) return EnvelopeStepper.MemoryNeeded(ep.DeviceSpec());
            if (p is SpatialEnvelopeProblem sp && sp.DeviceSpec() != null) return SpatialStepper.MemoryNeeded(sp.DeviceSpec());
            if (p is Crystals.Chi2Problem cp && cp.DeviceSpec() != null) return Chi2Stepper.MemoryNeeded(cp.DeviceSpec());
            if (p is FieldProblem fp && fp.DeviceSpec() != null) return FieldStepper.MemoryNeeded(fp.DeviceSpec());
            return 0;
        }

        /// <summary>Concurrent propagations allowed on a device for this problem: the slots, fewer when that many would not fit in the device memory.</summary>
        private int SlotLimit(int dev, long needed)
        {
            int slots = ComputeBackends.Settings.DeviceSlots > 0 ? ComputeBackends.Settings.DeviceSlots : DefaultDeviceSlots;
            long total = TotalBytes(dev), cap = ComputeBackends.Settings.GpuMemoryLimitBytes;
            if (cap > 0 && (total <= 0 || cap < total)) total = cap;   // compute.gpuMemoryLimitBytes: only as many propagations at once as fit under the cap
            return GpuMemory.MaxConcurrent(needed, total, slots);
        }

        /// <summary>Why this back-end would not run <paramref name="p"/> (null when it would).</summary>
        public string WhyNot(IPropagationProblem p)
        {
            if (Unavailable != null) return Unavailable;
            int dev = SelectDevice(IsAuto);
            if (dev < 0)
                return !SingleRun && _devices.Any(d => SingleOnly(d.Index)) && !_devices.Any(d => d.Usable)
                    ? "no device with double precision (single-precision-only devices are used with compute.precision \"single\")" : "no usable device selected";
            var info = _devices[dev];
            var overCap = GpuMemory.OverLimit(NeededBytes(p), ComputeBackends.Settings.GpuMemoryLimitBytes);
            if (overCap != null) return overCap;
            bool fp32Only = !info.DoublePrecision;           // reached only with compute.precision "single"
            bool vendorFft = HasVendorFft && !fp32Only;
            if (p is EnvelopeProblem ep)
            {
                var spec = ep.DeviceSpec();
                if (spec == null) return "the element uses " + (ep.DeviceUnsupportedReason ?? "a feature only the CPU implements");
                if (IsAuto && spec.Plasma != null) return SequentialScanReason;
                if (fp32Only && !EnvelopeStepper.SupportsReduced(spec)) return "the element needs double precision (a 1-D plasma, or a grid that is not a power of two), which device #" + dev + " " + info.Name + " does not have";
                if (spec.N % 2 != 0) return "odd grid size";
                if (!vendorFft && !GpuFft.BuiltInSupports(spec.N)) return "grid size " + spec.N + " is not a power of two (built-in GPU FFT)";
                int pts = spec.N * (spec.Scalar ? 1 : 2);
                if (pts < MinPoints(false)) return "small problem (" + pts + " samples < gpuMinPoints " + MinPoints(false) + ")";
                if (!GpuMemory.Fits(EnvelopeStepper.MemoryNeeded(spec), FreeBytes(dev))) return "not enough free device memory (" + GpuMemory.Short(EnvelopeStepper.MemoryNeeded(spec), FreeBytes(dev)) + ")";
                return null;
            }
            if (p is SpatialEnvelopeProblem sp)
            {
                var spec = sp.DeviceSpec();
                if (spec == null) return "the spatial element uses a feature only the CPU implements (" + sp.DeviceUnsupportedReason + ")";
                if (IsAuto && (spec.Plasma != null && spec.Plasma.UsesExtensions || spec.Populations != null) && spec.M < AutoMinScanPoints)
                    return "the density (or population) histories run one per transverse point (M = " + spec.M + " < " + AutoMinScanPoints + "): a GPU work item runs each history sequentially, so a small grid may not pay (the threshold is a model, not measured on a double-precision GPU); name the back-end to run it there";
                if (fp32Only && !SpatialStepper.SupportsReduced(spec)) return "the spatial element needs double precision (PPT ionisation, a plasma extension, a population, or a size that is not a power of two), which device #" + dev + " " + info.Name + " does not have";
                if (!vendorFft && !GpuFft.BuiltInSupports(spec.N)) return "grid size " + spec.N + " is not a power of two (built-in GPU FFT)";
                if (spec.Cartesian && !vendorFft && (!GpuFft.BuiltInSupports(spec.Nx) || (spec.Ny > 1 && !GpuFft.BuiltInSupports(spec.Ny)))) return "transverse sizes must be powers of two (built-in GPU FFT)";
                long pts = (long)spec.N * spec.M * (spec.Vector ? 2 : 1);
                if (pts < MinPoints(true)) return "small problem (" + pts + " samples < gpuMinPoints " + MinPoints(true) + ")";
                if (!GpuMemory.Fits(SpatialStepper.MemoryNeeded(spec), FreeBytes(dev))) return "not enough free device memory (" + GpuMemory.Short(SpatialStepper.MemoryNeeded(spec), FreeBytes(dev)) + ")";
                return null;
            }
            if (p is Crystals.Chi2Problem cp)
            {
                var spec = cp.DeviceSpec();
                if (spec == null) return "the crystal uses " + cp.DeviceUnsupportedReason;
                if (IsAuto && !spec.Spatial && spec.Plasma != null) return SequentialScanReason;
                if (fp32Only && !Chi2Stepper.SupportsReduced(spec)) return "the crystal needs double precision (photo-ionisation and plasma in a 1-D crystal, or a size that is not a power of two), which device #" + dev + " " + info.Name + " does not have";
                if (!vendorFft && !GpuFft.BuiltInSupports(spec.N)) return "grid size " + spec.N + " is not a power of two (built-in GPU FFT)";
                if (spec.Cartesian && (!GpuFft.BuiltInSupports(spec.Nx) || (spec.Ny > 1 && !GpuFft.BuiltInSupports(spec.Ny)))) return "transverse sizes must be powers of two (built-in GPU FFT)";
                long pts = (long)spec.N * spec.K * spec.M;
                if (pts < MinPoints(spec.Spatial)) return "small problem (" + pts + " samples < gpuMinPoints " + MinPoints(spec.Spatial) + ")";
                if (!GpuMemory.Fits(Chi2Stepper.MemoryNeeded(spec), FreeBytes(dev))) return "not enough free device memory (" + GpuMemory.Short(Chi2Stepper.MemoryNeeded(spec), FreeBytes(dev)) + ")";
                return null;
            }
            if (p is FieldProblem fp)
            {
                var spec = fp.DeviceSpec();
                if (spec == null) return "the carrier-resolved element uses " + fp.DeviceUnsupportedReason;
                if (IsAuto && spec.Host != null) return CarrierPlasmaAutoReason;
                if (fp32Only && !FieldStepper.SupportsReduced(spec)) return "the carrier-resolved element needs double precision (orientational or user-defined responses, a THz split, or a grid that is not a power of two), which device #" + dev + " " + info.Name + " does not have";
                if (spec.N % 2 != 0) return "odd grid size";
                if (!vendorFft && !GpuFft.BuiltInSupports(spec.N)) return "grid size " + spec.N + " is not a power of two (built-in GPU FFT)";
                if (spec.N < MinPoints(false)) return "small problem (" + spec.N + " samples < gpuMinPoints " + MinPoints(false) + ")";
                if (!GpuMemory.Fits(FieldStepper.MemoryNeeded(spec), FreeBytes(dev))) return "not enough free device memory (" + GpuMemory.Short(FieldStepper.MemoryNeeded(spec), FreeBytes(dev)) + ")";
                return null;
            }
            return "this kind of element (" + p.GetType().Name + ") runs on the CPU";
        }

        public bool Supports(IPropagationProblem p) => WhyNot(p) == null;

        /// <summary>Default concurrent element propagations per device ("compute": {"deviceSlots"}).</summary>
        public const int DefaultDeviceSlots = 4;

        /// <summary>Counts the propagations running on one device (Phase D: concurrent runs share the device through
        /// separate streams; the gate keeps memory and queue depth bounded).</summary>
        private sealed class SlotGate
        {
            private int _busy;
            public int Busy { get { lock (this) return _busy; } }
            public bool Enter(int limit, bool wait)
            {
                lock (this)
                {
                    while (_busy >= limit) { if (!wait) return false; System.Threading.Monitor.Wait(this); }
                    _busy++;
                    return true;
                }
            }
            public void Exit() { lock (this) { _busy--; System.Threading.Monitor.PulseAll(this); } }
        }
        private readonly Dictionary<int, SlotGate> _gates = new Dictionary<int, SlotGate>();
        private SlotGate Gate(int dev) { lock (_gates) { if (!_gates.TryGetValue(dev, out var g)) _gates[dev] = g = new SlotGate(); return g; } }

        /// <summary>Propagations running on device <paramref name="dev"/> now.</summary>
        public int RunningOn(int dev) => Gate(dev).Busy;

        public Complex[] Propagate(IPropagationProblem p, Complex[] a0, StepperSettings st, StepStatistics stats, Action<double> progress)
        {
            // a study batch on a device: wait for the other points and run them as one ensemble (Numerics/Ensemble.cs)
            var gate = EnsembleGate.Current;
            if (gate != null)
            {
                var key = EnsembleKey(p, st);
                if (key != null) return gate.Submit(new EnsembleJob { Problem = p, Initial = a0, Settings = st, Stats = stats, Progress = progress, Key = key }, this);
            }
            return PropagateOne(p, a0, st, stats, progress);
        }

        /// <summary>Default largest ensemble (members per launch); the study key "ensemble" sets it (EnsembleGate.MaxMembers).</summary>
        public const int DefaultEnsembleMax = 256;

        /// <summary>Note of an element whose nonlinear operator ran in single precision.</summary>
        public const string MixedNote = "mixed precision: nonlinear operator and its FFTs in single precision (compute.precision)";
        /// <summary>Note of an element whose state, linear step and nonlinear operator ran in single precision.</summary>
        public const string SingleNote = "single precision: state, linear step and nonlinear operator in FP32 (compute.precision)";

        public string EnsembleKey(IPropagationProblem p, StepperSettings st)
        {
            if (!(p is EnvelopeProblem ep) || WhyNot(p) != null || ComputeBackends.Settings.Reduced) return null;   // ensembles run in double only
            if (string.Equals(st.Method, "rk4ip", StringComparison.OrdinalIgnoreCase) || string.Equals(st.Method, "fixed", StringComparison.OrdinalIgnoreCase)) return null;
            var s = ep.DeviceSpec();
            if (s == null || s.Responses != null || s.Plasma != null || s.CubicAnisotropy != 0 || s.KerrWeight != null || s.AreaWeight != null || s.HasHigherOrderKerr) return null;   // the ensemble kernel has no cubic, higher-order or weighted term
            bool raman = s.RamanKernelFreq != null && s.RamanFraction > 0 && s.N2 != 0;
            var inv = CultureInfo.InvariantCulture;
            return string.Join("|", Name, string.Join(",", SelectDevices(IsAuto)), s.N.ToString(inv), s.Scalar ? "s" : "v", raman ? "R" + Hash(s.RamanKernelFreq) + Hash(s.RamanAnisoFreq) : "-",
                s.RotationalKernelFreq != null ? "Q" + Hash(s.RotationalKernelFreq) : "-", s.SelfSteepening ? "S" + Hash(s.OmegaOffset) + s.OmegaCenter.ToString("R", inv) : "-", s.PositiveMask != null ? "P" + Hash(s.PositiveMask) : "-",
                s.DTime.ToString("R", inv), st.Tolerance.ToString("R", inv), st.MaxNonlinearPhasePerStepRad.ToString("R", inv), st.MaxStepM.ToString("R", inv),
                st.MinStepM.ToString("R", inv), st.MaxSteps.ToString(inv), st.MaxAreaChangePerStep.ToString("R", inv));
        }

        private static string Hash(Complex[] a) { if (a == null) return "0"; ulong h = 14695981039346656037UL; foreach (var c in a) { h = (h ^ (ulong)BitConverter.DoubleToInt64Bits(c.Real)) * 1099511628211UL; h = (h ^ (ulong)BitConverter.DoubleToInt64Bits(c.Imaginary)) * 1099511628211UL; } return h.ToString("x16"); }
        private static string Hash(double[] a) { if (a == null) return "0"; ulong h = 14695981039346656037UL; foreach (var c in a) h = (h ^ (ulong)BitConverter.DoubleToInt64Bits(c)) * 1099511628211UL; return h.ToString("x16"); }

        /// <summary>Tests: when set, a study-ensemble part on device d fails with the returned message (null: no failure), as a driver error would.</summary>
        public static Func<int, string> InjectedEnsembleFailure;
        /// <summary>Device launches of study ensembles since the process started (tests: how a study was split) and members that fell back to the CPU.</summary>
        public static int EnsembleLaunchCount, EnsembleCpuFallbackCount;

        public void PropagateEnsemble(IList<EnsembleJob> jobs)
        {
            var list = new List<EnsembleJob>(jobs);
            if (list.Count == 1) { Alone(list[0], null); return; }
            RunSplit(list, SelectDevices(IsAuto));
        }

        private void Alone(EnsembleJob j, string note) { if (note != null) j.Stats.Notes.Add(note); j.Result = PropagateOne(j.Problem, j.Initial, j.Settings, j.Stats, j.Progress); }

        private static void ResetStats(StepStatistics s) { s.Accepted = 0; s.Rejected = 0; s.BIntegralRad = 0; s.BIntegralPulseAveragedRad = double.NaN; s.MinStepM = double.PositiveInfinity; s.MaxStepM = 0; }

        /// <summary>Runs the jobs over <paramref name="devs"/>: in order, as contiguous equal parts (part i = jobs [i n / k, (i + 1) n / k)), one part per device
        /// entry, concurrently on separate streams; every member is integrated exactly as in a single ensemble, so the result does not depend on k. A part
        /// whose device fails is re-run over the devices that did not fail, and on the CPU when none is left.</summary>
        private void RunSplit(List<EnsembleJob> jobs, List<int> devs)
        {
            if (jobs.Count == 0) return;
            if (devs.Count == 0)
            {
                foreach (var j in jobs)
                {
                    j.Stats.Notes.Add(Name + ": no usable device left for the study ensemble; ran on the CPU"); ResetStats(j.Stats);
                    System.Threading.Interlocked.Increment(ref EnsembleCpuFallbackCount);
                    j.Result = Steppers.PropagateCpu(j.Problem, j.Initial, j.Settings, j.Stats, j.Progress);
                }
                return;
            }
            int k = Math.Min(devs.Count, jobs.Count), n = jobs.Count;
            var parts = new List<EnsembleJob>[k]; var failed = new List<EnsembleJob>[k]; var why = new string[k];
            for (int i = 0; i < k; i++) parts[i] = jobs.GetRange(i * n / k, (i + 1) * n / k - i * n / k);
            if (k > 1)
            {
                string split = Name + ": the study's " + n + " points are split over " + k + " devices (" + string.Join(", ", devs.Take(k).Select(d => "#" + d)) + ") in order";
                foreach (var j in jobs) j.Stats.Notes.Add(split);
            }
            void RunPart(int i) { failed[i] = RunOnDevice(parts[i], devs[i], out why[i]); }
            if (k == 1) RunPart(0);
            else
            {
                var cur = ComputeBackends.Current; var set = ComputeBackends.Settings;
                var tasks = new System.Threading.Tasks.Task[k - 1];
                for (int i = 1; i < k; i++)
                {
                    int ii = i;
                    tasks[i - 1] = System.Threading.Tasks.Task.Run(() => { ComputeBackends.Current = cur; ComputeBackends.Settings = set; RunPart(ii); });
                }
                Exception first = null;
                try { RunPart(0); } catch (Exception ex) { first = ex; }
                try { System.Threading.Tasks.Task.WaitAll(tasks); }
                catch (AggregateException ae) { first = first ?? ae.InnerExceptions[0]; }
                if (first != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(first).Throw();
            }
            var redo = new List<EnsembleJob>(); var bad = new HashSet<int>(); string msg = null;
            for (int i = 0; i < k; i++) if (failed[i].Count > 0) { redo.AddRange(failed[i]); bad.Add(devs[i]); msg = msg ?? why[i]; }
            if (redo.Count == 0) return;
            var healthy = devs.Take(k).Where(d => !bad.Contains(d)).ToList();
            string again = Name + " ensemble failed on device" + (bad.Count > 1 ? "s " : " ") + string.Join(", ", bad.OrderBy(d => d).Select(d => "#" + d)) + " (" + msg + "); "
                + (healthy.Count > 0 ? "re-run on " + string.Join(", ", healthy.Select(d => "#" + d)) : "ran on the CPU");
            foreach (var j in redo) { j.Stats.Notes.Add(again); ResetStats(j.Stats); }
            RunSplit(redo, healthy);
        }

        /// <summary>Largest ensemble per launch on a device for the study key "ensemble".</summary>
        private static int MaxMembers() { int m = EnsembleGate.Current?.MaxMembers > 0 ? EnsembleGate.Current.MaxMembers : DefaultEnsembleMax; return m < 1 ? 1 : m; }

        /// <summary>Runs <paramref name="jobs"/> on device <paramref name="dev"/> in launches of at most the ensemble size; returns the jobs that could not run
        /// there (a device error), with the reason in <paramref name="why"/>.</summary>
        private List<EnsembleJob> RunOnDevice(List<EnsembleJob> jobs, int dev, out string why)
        {
            var failed = new List<EnsembleJob>(); why = null;
            int max = MaxMembers();
            for (int start = 0; start < jobs.Count; start += max)
            {
                var part = jobs.GetRange(start, Math.Min(jobs.Count, start + max) - start);
                var f = RunChunk(part, dev, ref why);
                failed.AddRange(f);
            }
            return failed;
        }

        private List<EnsembleJob> RunChunk(List<EnsembleJob> jobs, int dev, ref string why)
        {
            var specs = jobs.Select(j => ((EnvelopeProblem)j.Problem).DeviceSpec()).ToList();
            long ensembleBytes = EnsembleStepper.MemoryNeeded(specs[0], jobs.Count);
            long cap = ComputeBackends.Settings.GpuMemoryLimitBytes;   // compute.gpuMemoryLimitBytes applies to each device
            if (jobs.Count > 1 && (!GpuMemory.Fits(ensembleBytes, FreeBytes(dev)) || (cap > 0 && ensembleBytes > cap)))
            {   // split in halves until it fits
                int h = jobs.Count / 2;
                string halved = Name + " #" + dev + ": an ensemble of " + jobs.Count + " study points does not fit the " + (cap > 0 && ensembleBytes > cap ? "compute.gpuMemoryLimitBytes cap (" + GpuMemory.Short(ensembleBytes, cap) + ")" : "free device memory (" + GpuMemory.Short(ensembleBytes, FreeBytes(dev)) + ")") + "; run as " + h + " + " + (jobs.Count - h);
                foreach (var j in jobs) j.Stats.Notes.Add(halved);
                var f = RunChunk(jobs.GetRange(0, h), dev, ref why);
                f.AddRange(RunChunk(jobs.GetRange(h, jobs.Count - h), dev, ref why));
                return f;
            }
            int slots = SlotLimit(dev, ensembleBytes);
            var gate = Gate(dev);
            gate.Enter(slots, true);
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            try
            {
                var inj = InjectedEnsembleFailure?.Invoke(dev);
                if (inj != null) throw new GpuException(inj);
                var ctx = Context(dev);
                var s = StreamFor(ctx);
                string note = "device: " + Name + " #" + dev + " " + ctx.Info.Name + (ctx.VendorFftName != null ? " (" + ctx.VendorFftName + ")" : " (built-in FFT)") + "; ensemble of " + jobs.Count + " study points in one launch";
                foreach (var j in jobs) { j.Stats.Notes.Add(note); j.Stats.BIntegralPulseAveragedRad = double.NaN; }   // not accumulated on the device: estimated by the executor
                using (var stp = new EnsembleStepper(s, specs))
                {
                    var outs = stp.Propagate(jobs.Select(j => j.Initial).ToList(), jobs.Select(j => j.Settings).ToList(), jobs.Select(j => j.Stats).ToList());
                    for (int i = 0; i < jobs.Count; i++) { jobs[i].Result = outs[i]; jobs[i].Progress?.Invoke(1.0); }
                }
                System.Threading.Interlocked.Increment(ref EnsembleLaunchCount);
                return new List<EnsembleJob>();
            }
            catch (GpuException ex)
            {
                why = ex.Message.Split('\n')[0];
                return new List<EnsembleJob>(jobs);
            }
            finally { gate.Exit(); Rest(this, dev, System.Diagnostics.Stopwatch.GetTimestamp() - t0); }
        }

        // compute.gpuUtilisation: the time before which the device counts as resting (Stopwatch ticks); every finished propagation pushes it on by t (1/u - 1)
        private readonly Dictionary<int, long> _restUntil = new Dictionary<int, long>();
        /// <summary>Device busy time and rest time added by compute.gpuUtilisation since the process started (seconds); RestS / BusyS = 1/u - 1.</summary>
        public double BusyS { get; private set; }
        public double RestS { get; private set; }
        private readonly object _restLock = new object();

        /// <summary>Sleeps so that the device is busy at most the fraction compute.gpuUtilisation of wall time: after a propagation of busy time
        /// <paramref name="busyTicks"/> (Stopwatch ticks) the device rests for t (1/u - 1); concurrent runs on one device add up, so the cap holds for each device, not per run.</summary>
        private static void Rest(GpuBackend b, int dev, long busyTicks, StepStatistics stats = null)
        {
            double u = ComputeBackends.Settings.GpuUtilisation;
            if (!(u > 0 && u < 1)) return;
            long now = System.Diagnostics.Stopwatch.GetTimestamp(), until, rest = (long)(busyTicks * (1.0 / u - 1.0));
            lock (b._restLock) { b._restUntil.TryGetValue(dev, out long prev); b._restUntil[dev] = until = Math.Max(prev, now) + rest; b.BusyS += busyTicks / (double)System.Diagnostics.Stopwatch.Frequency; b.RestS += rest / (double)System.Diagnostics.Stopwatch.Frequency; }
            stats?.Notes.Add("compute.gpuUtilisation " + u.ToString("G3", CultureInfo.InvariantCulture) + ": the device rests " + (rest / (double)System.Diagnostics.Stopwatch.Frequency).ToString("G3", CultureInfo.InvariantCulture) + " s after this element");
            double ms = (until - now) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            if (ms > 0) System.Threading.Thread.Sleep((int)Math.Min(int.MaxValue, Math.Ceiling(ms)));
        }

        /// <summary>Why this element's coefficients cannot be evaluated in single precision at the entry intensity (null when they can): the extra
        /// time-domain responses in float emulation, at the entry peak, above it (the headroom) and at 1e-6 of it (DeviceResponseCode.SinglePrecisionReason).</summary>
        private static string SinglePrecisionRangeReason(IPropagationProblem p, Complex[] a0)
        {
            if (p is EnvelopeProblem ep)
            {
                var s = ep.DeviceSpec();
                return s?.Responses?.SinglePrecisionReason(s.EntryPeakIntensityWPerM2(a0), s.ResponseOmega0, s.AreaAt(0), s.LengthM, s.Time, s.TArrivalAtStart, false);
            }
            if (p is SpatialEnvelopeProblem sp)
            {
                var s = sp.DeviceSpec();
                return s?.Responses?.SinglePrecisionReason(s.EntryPeakIntensityWPerM2(a0), s.ResponseOmega0, 1.0, s.LengthM, s.Time, s.TArrivalAtStart, true);
            }
            return null;
        }

        private Complex[] PropagateOne(IPropagationProblem p, Complex[] a0, StepperSettings st, StepStatistics stats, Action<double> progress)
        {
            var why = WhyNot(p);
            if (why != null) { stats.Notes.Add(Name + ": " + why + "; ran on the CPU"); return Steppers.PropagateCpu(p, a0, st, stats, progress); }
            int dev = SelectDevice(IsAuto);
            int slots = SlotLimit(dev, NeededBytes(p));   // the configured slots, fewer when that many such problems would not fit together
            var gate = Gate(dev);
            if (!gate.Enter(slots, !IsAuto)) { stats.Notes.Add(Name + ": all " + slots + " device slots busy; ran on the CPU"); return Steppers.PropagateCpu(p, a0, st, stats, progress); }
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            bool onDevice = false;
            try
            {
                var ctx = Context(dev);
                var s = StreamFor(ctx);
                onDevice = true;
                bool fp32Only = !ctx.Info.DoublePrecision;
                stats.Notes.Add("device: " + Name + " #" + dev + " " + ctx.Info.Name + (ctx.VendorFftName != null && !fp32Only ? " (" + ctx.VendorFftName + ")" : " (built-in FFT)")
                    + (fp32Only ? "; single precision only, used because compute.precision is \"single\"" : ""));
                if (p is ISampledSignals ss && ss.SampledSignals != null)   // as Steppers.PropagateCpu
                {
                    foreach (var n in ss.SampledSignals.SamplingNotes) if (!stats.Notes.Contains(n)) stats.Notes.Add(n);
                    foreach (var w in ss.SampledSignals.SamplingWarnings) if (!stats.Warnings.Contains(w)) stats.Warnings.Add(w);
                }
                var range = ComputeBackends.Settings.Reduced ? SinglePrecisionRangeReason(p, a0) : null;
                if (range != null && fp32Only)
                {
                    stats.Notes.RemoveAt(stats.Notes.Count - 1);
                    onDevice = false;
                    stats.Notes.Add(Name + ": " + range + ", and device #" + dev + " " + ctx.Info.Name + " has no double precision; ran on the CPU");
                    return Steppers.PropagateCpu(p, a0, st, stats, progress);
                }
                stats.BIntegralPulseAveragedRad = double.NaN;   // the device steppers do not accumulate it: NaN makes the executor estimate it (0 was reported as measured)
                var set = ComputeBackends.Settings;
                var prec = set.Single ? DevicePrecision.Single : set.Mixed ? DevicePrecision.Mixed : DevicePrecision.Double;
                string mode = set.Single ? "single" : "mixed";
                if (range != null)
                {
                    stats.Notes.Add(mode + " precision refused: " + range + "; ran in double");
                    prec = DevicePrecision.Double;
                }
                if (p is EnvelopeProblem ep)
                    using (var stp = new EnvelopeStepper(s, ep.DeviceSpec(), true, prec))
                    {
                        if (prec != DevicePrecision.Double)
                            stats.Notes.Add(stp.Precision == DevicePrecision.Single ? SingleNote : stp.Precision == DevicePrecision.Mixed ? MixedNote
                                : mode + " precision not available for this element (a 1-D plasma, or a grid that is not a power of two); ran in double");
                        return stp.Propagate(a0, st, stats, progress);
                    }
                if (p is Crystals.Chi2Problem cp)
                    using (var stp = new Chi2Stepper(s, cp.DeviceSpec(), true, prec))
                    {
                        if (prec != DevicePrecision.Double)
                            stats.Notes.Add(stp.Precision == DevicePrecision.Single ? SingleNote : stp.Precision == DevicePrecision.Mixed ? MixedNote
                                : mode + " precision not available for this crystal (photo-ionisation and plasma in a 1-D crystal, or a size that is not a power of two); ran in double");
                        return stp.Propagate(a0, st, stats, progress);
                    }
                if (p is FieldProblem fp)
                    using (var stp = new FieldStepper(s, fp.DeviceSpec(), true, prec))
                    {
                        if (prec != DevicePrecision.Double)
                            stats.Notes.Add(stp.Precision == DevicePrecision.Single ? SingleNote : stp.Precision == DevicePrecision.Mixed ? MixedNote
                                : mode + " precision not available for this carrier-resolved element (orientational or user-defined responses, a THz split, or a grid that is not a power of two); ran in double");
                        if (fp.DeviceSpec().Host != null) stats.Notes.Add("carrier-resolved plasma: the fields on the device, the plasma on the host");
                        return stp.Propagate(a0, st, stats, progress);
                    }
                var sp = (SpatialEnvelopeProblem)p;
                using (var stp = new SpatialStepper(s, sp.DeviceSpec(), true, prec))
                {
                    if (prec != DevicePrecision.Double)
                        stats.Notes.Add(stp.Precision == DevicePrecision.Single ? SingleNote : stp.Precision == DevicePrecision.Mixed ? MixedNote
                            : mode + " precision not available for this spatial element (PPT ionisation, a plasma extension, a population, or a size that is not a power of two); ran in double");
                    return stp.Propagate(a0, st, stats, progress);
                }
            }
            catch (GpuException ex)
            {
                stats.Notes.Add(Name + " failed (" + ex.Message.Split('\n')[0] + "); ran on the CPU");
                stats.Accepted = 0; stats.Rejected = 0; stats.BIntegralRad = 0; stats.BIntegralPulseAveragedRad = double.NaN; stats.MinStepM = double.PositiveInfinity; stats.MaxStepM = 0;
                return Steppers.PropagateCpu(p, a0, st, stats, progress);
            }
            finally { gate.Exit(); if (onDevice) Rest(this, dev, System.Diagnostics.Stopwatch.GetTimestamp() - t0, stats); }
        }

        /// <summary>Instrument read-outs (FROG, d-scan, cross-correlator): <paramref name="rows"/> transforms of length <paramref name="n"/> in one batch
        /// on the device (BatchTransforms). Null when done; else why the caller must use the CPU (small, busy, no memory, length, error).</summary>
        public string TryRowFft(Complex[] data, int rows, int n, int exponentSign, bool normalize)
        {
            if (Unavailable != null) return Unavailable;
            int dev = SelectDevice(IsAuto);
            if (dev < 0) return "no usable device selected";
            var info = _devices[dev];
            if (!info.DoublePrecision) return "device #" + dev + " " + info.Name + " has no double precision";
            if (!HasVendorFft && !GpuFft.BuiltInSupports(n)) return "length " + n + " is not a power of two (built-in GPU FFT)";
            long pts = (long)rows * n;
            if (pts < MinPoints(false)) return "small problem (" + pts + " samples < gpuMinPoints " + MinPoints(false) + ")";
            long needed = 16L * pts * 2 + 16L * n;   // data, FFT scratch, twiddles
            if (!GpuMemory.Fits(needed, FreeBytes(dev))) return "not enough free device memory (" + GpuMemory.Short(needed, FreeBytes(dev)) + ")";
            var gate = Gate(dev);
            if (!gate.Enter(SlotLimit(dev, needed), !IsAuto)) return "all device slots busy";
            try
            {
                var s = StreamFor(Context(dev));
                using (var buf = s.Context.Alloc(16L * pts))
                using (var fft = new GpuFft(s, n, rows, true))
                {
                    var host = data.Length == pts ? data : null;
                    if (host != null) s.Write(buf, host); else s.Write(buf, data, 0, (int)pts);
                    fft.Transform(buf, exponentSign, normalize);
                    var outp = host ?? new Complex[pts];
                    s.Read(buf, outp);
                    if (host == null) Array.Copy(outp, data, pts);
                }
                return null;
            }
            catch (GpuException ex) { return Name + " failed (" + ex.Message.Split('\n')[0] + ")"; }
            finally { gate.Exit(); }
        }

        public JsonObject SelfTest(int device, bool benchmark) => GpuSelfTest.Run(this, device, benchmark);
    }

    /// <summary>"cuda": NVIDIA GPUs through the driver API + NVRTC (+ cuFFT / cuBLAS).</summary>
    public sealed class CudaBackend : GpuBackend
    {
        private CudaApi _api;
        public override string Name => "cuda";
        public override int Priority => 20;

        protected override string Discover(List<ComputeDeviceInfo> devices, List<string> notes)
        {
            _api = CudaApi.TryLoad(out var why, out var n);
            notes.AddRange(n);
            if (_api == null) return why;
            unsafe
            {
                int count = 0, ver = 0;
                _api.DriverGetVersion(&ver);
                int e = _api.DeviceGetCount(&count);
                if (e != 0) return "cuDeviceGetCount failed: " + _api.Error(e);
                for (int i = 0; i < count; i++)
                {
                    int dev; _api.DeviceGet(&dev, i);
                    nuint mem = 0; _api.DeviceTotalMem(&mem, dev);
                    int major = _api.Attribute(dev, CudaApi.ATTR_CC_MAJOR), minor = _api.Attribute(dev, CudaApi.ATTR_CC_MINOR);
                    devices.Add(new ComputeDeviceInfo
                    {
                        Backend = "cuda", Index = i, Name = _api.DeviceName(dev), Vendor = "NVIDIA", Driver = "CUDA driver " + ver / 1000 + "." + ver % 1000 / 10,
                        ComputeUnits = _api.Attribute(dev, CudaApi.ATTR_MULTIPROCESSOR_COUNT), MemoryBytes = (long)mem, DoublePrecision = true, Usable = major >= 5,
                        Notes = "compute capability " + major + "." + minor + "; " + string.Join(", ", notes) + (major >= 5 ? "" : "; compute capability below 5.0 is not supported")
                    });
                }
                if (count == 0) return "the NVIDIA driver reports no CUDA device";
            }
            return null;
        }

        protected override GpuContext CreateContext(int index) => new CudaContext(_api, index, Devices[index]);
        protected override bool HasVendorFft => _api != null && _api.Cufft != null;
    }

    /// <summary>"opencl": any OpenCL 1.2 device with double precision (NVIDIA, AMD, Intel GPUs; CPU runtimes such as
    /// PoCL for testing).</summary>
    public sealed class OpenClBackend : GpuBackend
    {
        private List<OpenClApi> _apis = new List<OpenClApi>();
        private List<OpenClDeviceRef> _refs = new List<OpenClDeviceRef>();
        public override string Name => "opencl";
        public override int Priority => 10;

        protected override string Discover(List<ComputeDeviceInfo> devices, List<string> notes)
        {
            _apis = OpenClApi.LoadAll(out var why);
            if (_apis.Count == 0) return why;
            notes.Add("OpenCL " + string.Join(" + ", _apis.Select(a => System.IO.Path.GetFileName(a.Lib.Path))));
            _refs = OpenClDevices.List(_apis, out why);
            devices.AddRange(_refs.Select(r => r.Info));
            return _refs.Count == 0 ? why : null;
        }

        protected override bool AutoEligible(int index) => !_refs[index].IsCpu || Environment.GetEnvironmentVariable("ULTRAFAST_OPENCL_ALLOW_CPU") == "1";
        protected override bool SingleOnly(int index) => index < _refs.Count && !_refs[index].Info.DoublePrecision;
        protected override GpuContext CreateContext(int index) => new OpenClContext(_refs[index].Api, _refs[index]);
    }
}
