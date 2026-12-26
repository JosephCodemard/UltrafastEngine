using System;
using UltrafastEngine.Materials;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Threading;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Pulses;
using UltrafastEngine.Results;

namespace UltrafastEngine.Engine
{
    /// <summary>Per-element diagnostics row (one line of elements.csv).</summary>
    public sealed class ElementRecord
    {
        /// <summary>A copy whose energies and losses can change without touching this one.</summary>
        public ElementRecord Copy()
        {
            var c = (ElementRecord)MemberwiseClone();
            c.LossJ = new Dictionary<string, double>(LossJ, StringComparer.OrdinalIgnoreCase);
            c.Values = new Dictionary<string, double>(Values);
            return c;
        }

        public int Index; public string Id, Type, Label;
        public double LengthM, CumulativeLengthM;
        public double EnergyInJ, EnergyOutJ;
        public Dictionary<string, double> LossJ = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        public PulseSummary Out;
        /// <summary>Lab-frame arrival time of the carrier group delay after this element (s).</summary>
        public double ArrivalS;
        public DispersionPoint Own, System;
        public double BIntegralRad, CumulativeBIntegralRad;
        /// <summary>B-integral with the index change weighted by power over the pulse (on axis), and additionally weighted by intensity over a
        /// Gaussian beam's cross-section (1/2 of the pulse-averaged value in the 1-D model). NaN where not computed (spatial and crystal elements).</summary>
        public double BIntegralPulseAveragedRad = double.NaN, BIntegralBeamAveragedRad = double.NaN;
        public StepStatistics Steps;
        public double PeakIntensityWPerM2 = double.NaN, PeakFluenceJPerM2 = double.NaN, LidtFluenceJPerM2 = double.NaN, LidtMargin = double.NaN;
        public double OutsideDataFraction = double.NaN;
        /// <summary>Peak power entering a nonlinear element divided by the critical power for self-focusing,
        /// P_cr = 3.77 lambda^2 / (8 pi n0 n2). Spatial effects are not modelled at L0: values above ~0.3 deserve care.</summary>
        public double CriticalPowerRatio = double.NaN;
        public bool Probe;
        public List<string> Notes = new List<string>();
        /// <summary>Warnings raised while the linear terms were applied; moved to the run's warnings after the element.</summary>
        internal List<string> TermWarnings = new List<string>();
        public List<string> Terms = new List<string>();
        /// <summary>Fields produced by the element but not followed (e.g. idler, residual pump), with their summaries.</summary>
        public Dictionary<string, PulseSummary> Byproducts = new Dictionary<string, PulseSummary>(StringComparer.OrdinalIgnoreCase);
        /// <summary>Auxiliary beams an active element took in: field name -> description (source, beam, delay).</summary>
        public Dictionary<string, string> Aux = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        /// <summary>Element-specific arrays (gain spectrum, inversion vs z, energy per pass ...), exported as
        /// "el_&lt;id&gt;_&lt;name&gt;" in result.npz.</summary>
        public List<Serialization.NdArray> Arrays = new List<Serialization.NdArray>();

        public void AddArray(string name, double[] data, string unit, string description, params int[] shape)
            => Arrays.Add(new Serialization.NdArray("el_" + Results.RunResult.Sanitize(Id) + "_" + name, data, shape) { Unit = unit, Description = "element " + Id + ": " + description });
        /// <summary>Spatial elements: second-moment beam radius and M^2 at the exit, true peak fluence.</summary>
        public double BeamRadiusXM = double.NaN, BeamRadiusYM = double.NaN, BeamQualityM2 = double.NaN;
        /// <summary>Centre wavelength of the beam leaving the element (changes after SHG, idler output...).</summary>
        public double CarrierWavelengthM = double.NaN;
        public string Representation;
        public Dictionary<string, double> Values = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Compact snapshot of the pulse at a probe (cropped to its support and decimated).</summary>
    public sealed class ProbeSnapshot
    {
        public string Id;
        public double[] TimeS, PowerW, OmegaRadPerS, WavelengthM, SpectrumPerOmega, PhaseRad;
    }

    public delegate void ProgressCallback(string elementId, int elementIndex, int elementCount, double fraction);

    /// <summary>
    /// Executes a <see cref="CompiledRun"/>: walks the elements, applies linear terms (with per-mechanism energy
    /// accounting), integrates nonlinear segments, records diagnostics and probe snapshots, then runs the
    /// instruments.
    /// </summary>
    public static partial class Executor
    {
        public static RunResult Execute(CompiledRun cr, ProgressCallback progress = null, CancellationToken cancel = default)
        {
            // compute back-end and threads for this run
            var prevBackend = ComputeBackends.Current; var prevFft = Fft.Provider; var prevMath = CpuMath.Current; int prevThreads = ParallelismSettings.MaxDegreeOfParallelism;
            if (!string.IsNullOrEmpty(cr.Run.ComputeCpuMath)) { var mn = CpuMath.Select(cr.Run.ComputeCpuMath); if (mn != null) cr.Warnings.Add(mn); }
            if (!string.IsNullOrEmpty(cr.Run.ComputeFft)) { var fn = FftProviders.Select(cr.Run.ComputeFft); if (fn != null) cr.Warnings.Add(fn); }
            var bname = ComputeBackends.Resolve(cr.Run.ComputeBackend);
            var b = ComputeBackends.Get(bname);
            if (b == null) { cr.Warnings.Add("compute back-end \"" + bname + "\" is not available (installed: " + string.Join(", ", ComputeBackends.Available.Select(x => x.Name)) + "); using cpu."); b = ComputeBackends.Get("cpu"); }
            try
            {
                ComputeBackends.Current = b;
                ComputeBackends.Settings = new ComputeSettings { Device = ComputeBackends.ResolveDevice(cr.Run.ComputeDevice), Devices = ComputeBackends.OverrideDevice >= 0 ? null : cr.Run.ComputeDevices, GpuMinPoints = cr.Run.GpuMinPoints, DeviceSlots = cr.Run.DeviceSlots, GpuMemoryLimitBytes = cr.Run.GpuMemoryLimitBytes, GpuUtilisation = cr.Run.GpuUtilisation, Options = cr.Run.ComputeOptions, Precision = cr.Run.ComputePrecision ?? "double" };
                if (ComputeBackends.Settings.Reduced)
                {
                    string prec = ComputeBackends.Settings.Precision;
                    if (b is AutoBackend || b is IDeviceBackend) cr.Warnings.Add(Specs.RunSpec.ReducedPrecisionWarning(prec));   // every reduced-precision run says what to expect
                    else cr.Warnings.Add("compute.precision \"" + prec + "\" applies to the GPU back-ends only; the " + b.Name + " back-end computes in double precision.");
                }
                if (cr.Run.Threads > 0) ParallelismSettings.MaxDegreeOfParallelism = cr.Run.Threads;
                var r = Execute(cr, progress, cancel, true);
                r.FftName = Fft.Provider.Name; r.CpuMathName = CpuMath.Current.Name;
                if (!(b is CpuBackend)) r.Notes.Add("compute back-end: " + b.Description);
                return r;
            }
            finally { ComputeBackends.Current = prevBackend; Fft.Provider = prevFft; CpuMath.Current = prevMath; ComputeBackends.Settings = null; ParallelismSettings.MaxDegreeOfParallelism = prevThreads; }
        }

        /// <summary>
        /// Run a list of compiled elements on a pulse (no instruments): used by composite elements such as the
        /// oscillator cavity, once per round trip. The records are returned in the result.
        /// </summary>
        public static RunResult RunElements(CompiledRun parent, IEnumerable<CompiledElement> elements, PulseField input, CancellationToken cancel = default)
        {
            var list = elements.ToList();
            if (list.Any(x => x.Enabled && PersistingPlasma(MediumOf(x)) != null))
                throw new Models.ModelException("ionization.persist is not available inside an oscillator or resonator model (each round trip is its own execution, so the plasma would reset). Use a ringDown loop in the system, or remove persist.");
            if (list.Any(x => x.Enabled && PopulationResponse.Persisting(MediumOf(x))))
                throw new Models.ModelException("persist is not available for a population inside an oscillator or resonator model (each round trip is its own execution, so the states would reset). Use a ringDown loop in the system, or remove persist.");
            var sub = new CompiledRun { System = parent.System, Run = parent.Run, Registry = parent.Registry, Grid = input.Grid, Input = input, GridPlan = parent.GridPlan, RequestedOmega0 = parent.RequestedOmega0 };
            sub.Elements.AddRange(list);
            return Execute(sub, null, cancel, false);
        }

        /// <summary>
        /// Execute from element <paramref name="startIndex"/> on, reusing the state of <paramref name="baseResult"/> before it
        /// (prefix caching in parameter studies). Valid when the elements before startIndex compile identically and the grid
        /// is the same (studies freeze the grid).
        /// </summary>
        public static RunResult ExecuteFrom(CompiledRun cr, RunResult baseResult, int startIndex, CancellationToken cancel = default)
            => Execute(cr, null, cancel, true, baseResult, startIndex);

        private static RunResult Execute(CompiledRun cr, ProgressCallback progress, CancellationToken cancel, bool measure, RunResult resumeBase = null, int resumeIndex = 0)
        {
            var sw = Stopwatch.StartNew();
            var axes = new Dictionary<FrequencyGrid, OmegaAxis>();
            OmegaAxis AxisOf(FrequencyGrid g) { if (!axes.TryGetValue(g, out var ax)) axes[g] = ax = OmegaAxis.FromGrid(g); return ax; }
            var res = new RunResult { Compiled = cr, Input = cr.Input };
            res.Notes.AddRange(cr.Notes); res.Warnings.AddRange(cr.Warnings);
            int snapPoints = cr.Run.Outputs.MaxPoints > 0 ? cr.Run.Outputs.MaxPoints : 2048;
            var pulse = cr.Input;
            res.At["input"] = pulse;
            TailLedger tail = null;
            var tailKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "end" };
            if (measure && cr.Run.Grid.TailEnabled)
            {
                if (resumeBase != null) res.Notes.Add("grid.tail is not used in prefix-cached study runs");
                else
                {
                    foreach (var ispec in cr.Run.Instruments) tailKeys.Add(ispec.GetString("at", "end"));
                    foreach (var pe in cr.Elements.Where(x => x.Probe)) tailKeys.Add(pe.Id);
                    double mainW = cr.Grid.N * cr.Grid.DTime;
                    double sat = Compiler.SatelliteRoom(cr.Elements.Where(x => x.Enabled), cr.Run.Grid.SatelliteLevel);
                    double wTail = double.IsNaN(cr.Run.Grid.TailWindowS) ? Math.Max(8 * mainW, 2.5 * (2 * sat + mainW)) : cr.Run.Grid.TailWindowS;
                    if (wTail < 2 * mainW) { res.Warnings.Add("grid.tail.windowS is shorter than twice the main window; using twice the main window."); wTail = 2 * mainW; }
                    tail = new TailLedger(cr.Grid, wTail, cr.Run.Grid.MaxN);
                    res.Notes.Add(string.Format(CultureInfo.InvariantCulture, "Delayed-light ledger: tail grid N = {0} ({1}x the main grid), window {2:G4} ps, dt {3:G4} fs; linear elements act on main + tail exactly, nonlinear elements on the main field (the tail's own nonlinear propagation and main x tail interference are neglected).",
                        tail.Long.N, tail.Factor, tail.WindowS * 1e12, tail.Long.DTime * 1e15));
                    if (tail.WindowS < wTail * 0.999) res.Warnings.Add(string.Format(CultureInfo.InvariantCulture, "grid.maxN limits the tail window to {0:G4} ps (wanted {1:G4} ps).", tail.WindowS * 1e12, wTail * 1e12));
                }
            }
            var path = new PathLedger();
            int count = cr.Elements.Count;
            int first = 0;
            // the carried Kerr-lensed beam (CarriedBeam.cs) is not kept in the records: a run with a kerrLens element in the prefix runs in full
            bool lensInPrefix = resumeBase != null && cr.Elements.Take(Math.Min(resumeIndex, count)).Any(x => x.Enabled && (x.Nonlinear?.KerrLens != null || x.FaceSegments.Any(f => f.Segment.Thermal != null)) && x.BeamOut != null);
            if (lensInPrefix) res.Notes.Add("prefix cache: not used, a kerrLens element or a heated mirror before the changed one carries its run-time beam on");
            bool persisting = HasPersistingState(cr);
            bool branched = cr.Graph?.IsBranched == true;
            ThzLedger thz = null;
            if (cr.Run.Physics.CarryThz)
            {
                if (branched) res.Notes.Add("physics.carryThz: the THz is not carried through a branched system");
                else
                {
                    thz = new ThzLedger();
                    // the reused elements' records hold no THz field to continue from
                    if (resumeBase != null && resumeIndex > 0) res.Notes.Add("prefix cache: not used, the THz field is carried between elements");
                    resumeBase = null;
                }
            }
            if (persisting && cr.GraphCache != null) { cr.GraphCache = null; res.Notes.Add("node cache: not used, a population or plasma density persists between passes"); }
            if (persisting && resumeBase != null && resumeIndex > 0) res.Notes.Add("prefix cache: not used, a population or plasma density persists between passes");
            if (!persisting && resumeBase != null && resumeIndex > 0 && !lensInPrefix && cr.Graph?.IsBranched != true && resumeBase.Output.Grid.N == cr.Grid.N && Math.Abs(resumeBase.Output.Grid.DTime - cr.Grid.DTime) < 1e-12 * cr.Grid.DTime)
            {
                first = Math.Min(resumeIndex, count);
                foreach (var rr in resumeBase.Records.Where(x => x.Index < first)) { res.Records.Add(rr); res.At[rr.Id] = resumeBase.At[rr.Id]; path.ArrivalS = rr.ArrivalS; path.CumulativeLengthM = rr.CumulativeLengthM; path.CumulativeBIntegralRad = rr.CumulativeBIntegralRad; path.System = rr.System; pulse = resumeBase.At[rr.Id]; }
                foreach (var sn in resumeBase.Snapshots.Where(x => res.At.ContainsKey(x.Id) && x.Id != "end")) res.Snapshots.Add(sn);
                res.Notes.Add("prefix cache: elements before #" + first + " reused from the nominal run");
            }
            var st = new ExecutionState { Populations = new PopulationStore(), Cr = cr, Res = res, Tail = tail, TailKeys = tailKeys, SnapPoints = snapPoints, AxisOf = AxisOf, Progress = progress, Cancel = cancel, Count = count, Thz = thz };
            // the elements reused from the nominal run count as passes (index overrides that read pass)
            for (int ei = 0; ei < first; ei++) { var ic = cr.Elements[ei].IndexContext; if (ic != null && cr.Elements[ei].Enabled) { st.Passes.TryGetValue(ic.PassKey, out int p0); st.Passes[ic.PassKey] = p0 + 1; } }
            if (measure && cr.Run.Outputs?.KeepProfiles == "used") st.KeepProfiles = ProfilesInUse(cr);
            if (branched) RunGraph(st);
            for (int ei = first; ei < count && !branched; ei++)
            {
                cancel.ThrowIfCancellationRequested();
                var el = cr.Elements[ei];
                if (!el.Enabled) continue;
                pulse = RunElement(st, ei, el, pulse, path);
            }
            if (!branched) tail = st.Tail; else tail = null;
            if (!branched) { res.Output = pulse; res.At["end"] = pulse; }
            if (tail != null && ReferenceEquals(pulse.Grid, tail.Main))
            {
                res.TailLedger = tail;
                res.TailAt["end"] = tail.TailField(pulse.RepRateHz);
                double eTail = tail.TailEnergyJ, eMain = pulse.TotalEnergyJ();
                if (eTail > cr.Run.Grid.TailWarnFraction * (eTail + eMain))
                    res.Warnings.Add(string.Format(CultureInfo.InvariantCulture, "The delayed-light tail holds {0:P2} of the output energy (more than {1:P1}): the neglected nonlinear propagation of the tail may matter.", eTail / (eTail + eMain), cr.Run.Grid.TailWarnFraction));
                double edge = tail.TailEdgeEnergyFraction();
                if (edge > 1e-3 && eTail > 1e-9 * eMain)
                    res.Warnings.Add(string.Format(CultureInfo.InvariantCulture, "{0:P2} of the tail energy is near the edge of the tail window ({1:G4} ps): the tail wraps around; raise grid.tail.windowS.", edge, tail.WindowS * 1e12));
            }
            if (!branched) { res.FinalArrivalS = path.ArrivalS; res.FinalSystem = path.System; }
            if (thz != null && thz.Active) { res.ThzEnergyJ = thz.EnergyJ; res.ThzPeakFieldVPerM = thz.PeakFieldVPerM(out _, out _, out _); }
            if (res.Output != null && cr.Run?.Pulse?.IsCw != true)
            {
                var so = PulseMetrics.Summarize(res.Output);
                if (so.PeakCount > 1)
                    res.Warnings.Add(string.Format(CultureInfo.InvariantCulture, "The output pulse has {0} separate peaks above half maximum: its FWHM ({1}) spans them all and holds {2:P1} of the energy; the main lobe around the highest peak is {3}{4:G4} fs wide and holds {5:P1} (mainLobeFwhmS, mainLobeEnergyFraction){6}; see also rmsWidthS, temporalStrehl or the temporal trace.", so.PeakCount, double.IsNaN(so.FwhmS) ? "undefined: the pulse reaches the edge of the time window" : (so.FwhmS * 1e15).ToString("G4", CultureInfo.InvariantCulture) + " fs", so.FwhmEnergyFraction, so.MainLobeAtWindowEdge ? "at least " : "", so.MainLobeFwhmS * 1e15, so.MainLobeEnergyFraction, so.MainLobeAtWindowEdge ? "; the main lobe reaches the edge of the time window, so its width is only a lower bound: enlarge the window" : ""));
            }

            if (measure && cr.Run.Outputs != null && cr.Run.Outputs.ZSnapshots > 0)
            {
                var got = new HashSet<string>(res.Records.Where(r => r.Arrays.Any(a => a.Name.EndsWith("_zsnap_z_m", StringComparison.Ordinal))).Select(r => r.Id), StringComparer.OrdinalIgnoreCase);
                foreach (var id in cr.Run.Outputs.ZSnapshotElements.Where(i => !got.Contains(i)))
                    res.Warnings.Add("outputs.zSnapshotElements names '" + id + "', which took no z snapshots: only bulk, fibre and other propagating nonlinear elements of non-zero length do (not spatial, active or linear elements). Name such an element or remove the id.");
                if (got.Count == 0 && cr.Run.Outputs.ZSnapshotElements.Count == 0)
                    res.Warnings.Add("outputs.zSnapshots is " + cr.Run.Outputs.ZSnapshots + " but no element took snapshots: only propagating nonlinear elements (bulk, fibre ...) do. Remove the option or add such an element.");
            }
            if (measure) MeasureInstruments(cr, res, cancel);
            Specs.Fidelity.Assess(res);
            res.FinishValidity();
            res.ElapsedS = sw.Elapsed.TotalSeconds;
            if (res.Validity.Count > 0 && (cr.Run.Physics.StrictValidity || Environment.GetEnvironmentVariable("ULTRAFAST_STRICT_VALIDITY") == "1"))
                throw new ValidityException(res);
            return res;
        }

        /// <summary>The rms angular-frequency width (rad/s) of the pulse's spectrum (power-weighted).</summary>
        private static double RmsSpectralWidth(PulseField p)
        {
            var s = p.SpectralIntensity(); var w = p.Grid.OmegaAbsolute;
            double s0 = 0, s1 = 0, s2 = 0;
            for (int i = 0; i < s.Length; i++) { s0 += s[i]; s1 += s[i] * w[i]; }
            if (!(s0 > 0)) return 0;
            double m = s1 / s0;
            for (int i = 0; i < s.Length; i++) s2 += s[i] * (w[i] - m) * (w[i] - m);
            return Math.Sqrt(s2 / s0);
        }

        /// <summary>What every element of a run shares while it executes.</summary>
        private sealed class ExecutionState
        {
            public CompiledRun Cr; public RunResult Res; public TailLedger Tail; public HashSet<string> TailKeys;
            public int SnapPoints, Count; public Func<FrequencyGrid, OmegaAxis> AxisOf;
            public ProgressCallback Progress; public CancellationToken Cancel;
            /// <summary>Branched systems: the input port of this run of an element, and the by-products it gave.</summary>
            public string InputPort; public Dictionary<string, PulseField> LastOutputs; public Dictionary<string, double> LastByproductTilts;
            /// <summary>outputs.keepProfiles = "used": the element ids whose profile is read later (null = keep all); LastId the previous element.</summary>
            public HashSet<string> KeepProfiles; public List<string> Pending = new List<string>();
            /// <summary>Runs so far per pass key (the material of an index override that reads pass; docs/reference/models.md#time-in-the-index).</summary>
            public Dictionary<string, int> Passes = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            /// <summary>outputs.zSnapshots: the sink of the nonlinear element being run (set by PropagateEnvelope / PropagateField, finished after the element).</summary>
            public ZSnapshotSink ZSnap;
            /// <summary>The carried THz field (physics.carryThz), or null.</summary>
            public ThzLedger Thz;
            /// <summary>The states of persisting populations between the passes of this execution (Physics/PopulationStore.cs).</summary>
            public PopulationStore Populations;
        }

        /// <summary>The nonlinear medium of an element (1-D or spatial), or null.</summary>
        private static NonlinearMedium MediumOf(CompiledElement el) => el.Nonlinear?.Medium ?? (el.Active as Transverse.SpatialBulkElement)?.Medium;

        /// <summary>True when a population or the plasma of an enabled element of the run persists between passes.</summary>
        internal static bool HasPersistingState(CompiledRun cr) => cr.Elements.Any(x => x.Enabled && (PopulationResponse.Persisting(MediumOf(x)) || PersistingPlasma(MediumOf(x)) != null));

        /// <summary>The plasma of <paramref name="m"/> when it persists between passes (ionization.persist), or null.</summary>
        internal static PlasmaResponse PersistingPlasma(NonlinearMedium m) => m?.ExtraResponses.OfType<PlasmaResponse>().FirstOrDefault(p => p.Persistence != null);

        /// <summary>Element ids whose output profile is read after the run: where an instrument is, the element before each (instruments that look
        /// at an element's input) and the last element. Probes take 1-D snapshots only and do not need the profile.</summary>
        private static HashSet<string> ProfilesInUse(CompiledRun cr)
        {
            var at = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "end" };
            foreach (var i in cr.Run.Instruments) { string a = i.GetString("at", "end").Replace(':', '#'); at.Add(a); at.Add(a.Split('#')[0]); }   // a port location id#port reads its element too
            var pedestal = cr.Run.Raw?.GetObject("analysis")?.GetObject("pedestalDecomposition");
            if (pedestal != null) at.Add(pedestal.GetString("at", "end"));
            var keep = new HashSet<string>(at, StringComparer.OrdinalIgnoreCase);
            var on = cr.Elements.Where(x => x.Enabled).ToList();
            if (cr.Graph?.IsBranched == true)
            {
                // a branched system: the elements that feed an instrument's element, and every element that ends on the output
                foreach (var edge in cr.Graph.Edges) if (at.Contains(edge.To) || edge.ToEnd) keep.Add(edge.From);
                return keep;
            }
            for (int i = 1; i < on.Count; i++) if (at.Contains(on[i].Id)) keep.Add(on[i - 1].Id);
            if (on.Count > 0) keep.Add(on[on.Count - 1].Id);
            return keep;
        }

        /// <summary>B-integral added by 1-D elements above which a carried profile no longer describes the pulse's spectrum (readings only).</summary>
        private const double StaleProfileBRad = 1.0;

        /// <summary>Run one element on one pulse, record it, and advance <paramref name="path"/>. A sequential system calls this
        /// for each element in turn.</summary>
        private static PulseField RunElement(ExecutionState st, int ei, CompiledElement el, PulseField pulse, PathLedger path)
        {
            var cr = st.Cr; var res = st.Res; var tail = st.Tail; var tailKeys = st.TailKeys; var AxisOf = st.AxisOf;
            var progress = st.Progress; var cancel = st.Cancel; int snapPoints = st.SnapPoints, count = st.Count;
            st.LastOutputs = null;
            double arrival = path.ArrivalS, cumLen = path.CumulativeLengthM, cumB = path.CumulativeBIntegralRad;
            var system = path.System;
            progress?.Invoke(el.Id, ei, count, 0.0);
            var rec = new ElementRecord { Index = ei, Id = el.Id, Type = el.Type, Label = el.Label, LengthM = el.LengthM, Probe = el.Probe, EnergyInJ = pulse.TotalEnergyJ() };
            rec.Notes.AddRange(el.Notes);
            if (el.IndexContext != null)
            {
                // the pass through elements of this material (loop round trips and packets included) and the lab time the frame enters
                var ic = el.IndexContext;
                st.Passes.TryGetValue(ic.PassKey, out int pass);
                ic.Pass = pass; ic.TRefLabS = arrival;
                st.Passes[ic.PassKey] = pass + 1;
                rec.Values["indexPass"] = pass;
            }
            foreach (var pop in PopulationResponse.In(MediumOf(el))) pop.Attach(st.Populations, el.Id, el.LengthM);
            var kept = PersistingPlasma(MediumOf(el));
            kept?.Persistence.Attach(st.Populations, el.Id, el.LengthM, kept);
            var own = new DispersionPoint();
            double omegaIn = pulse.Grid.CarrierOmega;
            // the Kerr-lensed beam carried from an earlier kerrLens element (null: the compile-time tracked beam holds); CarriedBeam.cs
            var carriedIn = path.CarriedBeam; Optics.BeamState carriedOut = null; bool lensedHere = false, endCarried = false;

            // outside-data check (sampled terms)
            foreach (var t in el.AllLinear.OfType<SampledGroupDelayTerm>())
            {
                double f = OutsideFraction(pulse, t.MinOmega, t.MaxOmega);
                rec.OutsideDataFraction = double.IsNaN(rec.OutsideDataFraction) ? f : Math.Max(rec.OutsideDataFraction, f);
            }

            el.Prepare?.Invoke(pulse, rec);
            double faceB = 0, faceBAvg = 0;
            // the thermoelastic bulge of a heated mirror (NaN: none), applied to the beam that leaves
            double thermalBulgeRadius = double.NaN, thermalTheta = 0; double[] thermalBasis = null;
            // a nonlinear coating (coating.nonlinear of a mirror, an interface or a face) runs before its surface's term in Pre or Post: the linear terms
            // before it, the segment, the rest
            // second harmonic of a coating: by-products of the element
            Dictionary<string, PulseField> shOut = null;
            PulseField ApplyWithSegments(PulseField pin, List<LinearTerm> terms, bool post)
            {
                var slots = el.FaceSegments.Where(x => x.InPost == post).OrderBy(x => post ? x.AtPost : x.AtPre).ToList();
                if (slots.Count == 0) return ApplyLinear(tail, pin, terms, AxisOf(pin.Grid), rec, ref own, AxisOf, cr.Run.Grid.TailExactSteps);
                int from = 0;
                foreach (var slot in slots)
                {
                    int at = Math.Min(post ? slot.AtPost : slot.AtPre, terms.Count);
                    if (at > from) pin = ApplyLinear(tail, pin, terms.GetRange(from, at - from), AxisOf(pin.Grid), rec, ref own, AxisOf, cr.Run.Grid.TailExactSteps);
                    from = Math.Max(from, at);
                    var sctx = new ActiveContext { Run = cr, Element = el, Record = rec, Result = res, Index = ei, Path = path, InputPort = st.InputPort, InGraph = cr.Graph?.IsBranched == true, ArrivalS = arrival, Cancel = cancel };
                    var host = slot.Segment.Host(rec.Values, rec.Notes, res.Warnings);
                    var entering = pin;
                    if (!slot.Segment.Chi2Only && !slot.Segment.ThermalOnly)
                    {
                        double eSeg = pin.TotalEnergyJ(), shape = KerrShapeFactor(pin), nSeg = PhotonNumber(pin);
                        var tvBook = new Physics.LayerModulationBooking();
                        pin = slot.Segment.Execute(sctx, pin, host, out double absorbed, tvBook);
                        double lost = eSeg - pin.TotalEnergyJ();
                        if (tvBook.Applied)
                        {
                            // the time-varying layer index (first order): its imaginary part absorbs, its real part exchanges energy with the modulation,
                            // the rest of its change of the field before r(omega) goes to the transmitted light
                            double toPopulations = 0;
                            foreach (var pa in tvBook.PopulationAbsorbedJ) { sctx.Energy("population " + pa.Key + ": absorbed", pa.Value); toPopulations += pa.Value; }
                            sctx.Energy("absorption", tvBook.AbsorbedJ - toPopulations);
                            sctx.Energy("time-varying index", tvBook.WorkJ);
                            sctx.Energy("transmitted (time-varying layer index)", tvBook.EnergyChangeJ - tvBook.AbsorbedJ - tvBook.WorkJ);
                            lost -= tvBook.EnergyChangeJ;
                            path.PhaseKnown = false;
                        }
                        // the carriers absorb. A Kerr-only coating conserves the energy without self-steepening and the photon number with it (the
                        // shock term moves energy between frequencies at a fixed photon number): the energy change is booked as "self-steepening" or
                        // "numerical", and a change of the conserved quantity above KerrConservationTolerance is a warning (a solver or model fault)
                        if (!slot.Segment.HasCarriers)
                        {
                            bool ss = slot.Segment.SelfSteepening;
                            sctx.Energy(ss ? "self-steepening" : "numerical", lost);
                            // with a time-varying layer index the check is on the Kerr part alone: the field just before that term (tvBook.Before)
                            // against the segment's input (the time-varying term changes energy and photon number by its own booked amounts)
                            var kerrOut = tvBook.Applied && tvBook.Before != null ? tvBook.Before : pin;
                            double drift = ss ? (nSeg > 0 ? (nSeg - PhotonNumber(kerrOut)) / nSeg : 0) : (eSeg > 0 ? (eSeg - kerrOut.TotalEnergyJ()) / eSeg : 0);
                            if (Math.Abs(drift) > KerrConservationTolerance)
                            {
                                string w = string.Format(CultureInfo.InvariantCulture,
                                    "Element '{0}' {1}: the Kerr-only coating changed the {2} by {3:G3} of its input (more than {4:G1}; it conserves the {2}{5}). The segment's result is in doubt: tighten grid.tolerance, refine the grid, or report the case.",
                                    el.Id, slot.Segment.KeyPath, ss ? "photon number" : "energy", drift, KerrConservationTolerance, ss ? " with self-steepening" : " without self-steepening");
                                if (!res.Warnings.Contains(w)) res.Warnings.Add(w);
                            }
                        }
                        else if (double.IsNaN(absorbed)) sctx.Energy("absorption", lost);
                        else { sctx.Energy("absorption", absorbed); sctx.Energy("transmitted (free carriers)", lost - absorbed); }
                        faceB += host.BIntegralRad;
                        // a thin segment: the pulse-averaged B is the peak B times the entry pulse's shape factor sum P^2 / (sum P max P)
                        faceBAvg += host.BIntegralRad * shape;
                        // the Kerr phase and the carriers' Drude phase change the carrier phase by an amount the path ledger does not hold
                        if (host.BIntegralRad != 0 || slot.Segment.HasCarriers) path.PhaseKnown = false;
                    }
                    SecondHarmonicEmission emission = null;
                    double pathPhase = path.PhaseRad + own.FramePhaseRad, pathDelay = path.FrameDelayS + own.FrameDelayS;
                    if (slot.Segment.Chi2 != null)
                    {
                        // into the main field when the grid was planned for it (GridPlanner requiredBands); an element inside another (a cavity) or a
                        // grid that lost the band keeps the second harmonic as a by-product
                        bool main = !slot.Segment.Chi2.ByProduct && HoldsSecondHarmonic(pin.Grid);
                        if (!slot.Segment.Chi2.ByProduct && !main)
                        {
                            string w = "Element '" + el.Id + "' " + slot.Segment.KeyPath + ".chi2: the grid at this element does not hold the second harmonic (a grid of a cavity, a new carrier); it is recorded as the by-product " + el.Id + "#sh, on which later elements do not act.";
                            if (!res.Warnings.Contains(w)) res.Warnings.Add(w);
                        }
                        pin = slot.Segment.SecondHarmonic(pin, host, main, out emission);
                    }
                    if (emission != null)
                    {
                        // the surface's own term now, so that its removed phase is known for the second harmonic (which holds r(2 omega) already)
                        var ownBefore = own;
                        if (at < terms.Count) { pin = ApplyLinear(tail, pin, terms.GetRange(at, 1), AxisOf(pin.Grid), rec, ref own, AxisOf, cr.Run.Grid.TailExactSteps); from = at + 1; }
                        emission.Reference(pathPhase, pathDelay, own.FramePhaseRad - ownBefore.FramePhaseRad, own.FrameDelayS - ownBefore.FrameDelayS);
                        if (shOut == null) shOut = new Dictionary<string, PulseField>(StringComparer.OrdinalIgnoreCase);
                        shOut["shBack"] = emission.ByProduct(true);
                        if (emission.MainField)
                        {
                            pin = emission.AddForward(pin, rec.Notes);
                            sctx.Energy("to coating second harmonic (back)", emission.BackJ);
                        }
                        else
                        {
                            shOut["sh"] = emission.ByProduct(false);
                            sctx.Energy("to " + el.Id + "#sh", emission.ForwardJ);
                            sctx.Energy("to " + el.Id + "#shBack", emission.BackJ);
                        }
                    }
                    if (slot.Segment.Thermal != null)
                    {
                        double before = pin.TotalEnergyJ();
                        var area = slot.Segment.S.Area(entering);
                        pin = slot.Segment.Thermal.Run(pin, slot.Segment.Basis, Math.Sqrt(2 * area.Item1 / Math.PI), host, out double bulgeRadius);
                        sctx.Energy("thermal (dn/dT)", before - pin.TotalEnergyJ());
                        if (!double.IsNaN(bulgeRadius)) { thermalBulgeRadius = bulgeRadius; thermalTheta = slot.Segment.Thermal.ThetaRad; thermalBasis = slot.Segment.Basis; }
                        path.PhaseKnown = false;
                    }
                    rec.Terms.Add(slot.Segment.Description);
                    if (tail != null) rec.Notes.Add("delayed-light tail: the nonlinear coating acts on the main field only; the tail passes the surface's linear terms");
                }
                if (from < terms.Count) pin = ApplyLinear(tail, pin, terms.GetRange(from, terms.Count - from), AxisOf(pin.Grid), rec, ref own, AxisOf, cr.Run.Grid.TailExactSteps);
                return pin;
            }
            var faces = el.Active as Transverse.SpatialBulkElement;
            var entryFaces = faces?.TakeFaces(el.Pre, pulse.Grid.CarrierOmega);
            var exitFaces = faces?.TakeFaces(el.Post, pulse.Grid.CarrierOmega);
            pulse = ApplyWithSegments(pulse, el.Pre, false);
            // narrow lines of a solver's background: the main grid cannot resolve them, so half before and half after, exactly on main + tail
            var solverBackground = (IEnumerable<LinearTerm>)el.Nonlinear?.Background ?? (el.Active as Transverse.SpatialBulkElement)?.Background;
            List<LinearTerm> smoothBackground = null, narrowHalf = null;
            if (tail != null && solverBackground != null && ReferenceEquals(pulse.Grid, tail.Main)) SplitNarrow(solverBackground, out smoothBackground, out narrowHalf);
            bool splitNarrow = narrowHalf != null && narrowHalf.Count > 0;
            if (splitNarrow) pulse = ApplyLinear(tail, pulse, narrowHalf, AxisOf(pulse.Grid), rec, ref own, AxisOf, cr.Run.Grid.TailExactSteps);
            Action<double> prog = progress == null && !cancel.CanBeCanceled ? (Action<double>)null : f => { progress?.Invoke(el.Id, ei, count, f); cancel.ThrowIfCancellationRequested(); };
            if (el.Active != null)
            {
                int eiCopy = ei;
                var actx = new ActiveContext
                {
                    Run = cr, Element = el, Record = rec, Result = res, Index = ei, Path = path, InputPort = st.InputPort, EntryFaces = entryFaces, ExitFaces = exitFaces, InGraph = cr.Graph?.IsBranched == true, ArrivalS = arrival, Progress = prog, BackgroundOverride = splitNarrow ? smoothBackground : null, Cancel = cancel,
                    DownstreamGrid = p => PlanDownstreamGrid(cr, p, eiCopy + 1, rec.Notes)
                };
                pulse = el.Active.Execute(actx, pulse);
                st.LastOutputs = actx.Byproducts; st.LastByproductTilts = actx.ByproductTiltXRad;
                if (!(el.Active is IReportsCarrierPhase) || actx.PhaseLost) path.PhaseKnown = false;
                path.PhaseRad *= actx.PathPhaseFactor;
                if (tail != null && el.Active is Transverse.SpatialBulkElement sbTail) tail.PropagateTail(splitNarrow ? smoothBackground : sbTail.Background, (m, dE) => AddLoss(rec, m, dE));
                else if (tail != null && el.Active is Gain.FiberAmplifierElement faTail)
                {
                    // a fibre with rate-equation gain: the tail crosses the fibre's dispersion and loss (not its gain)
                    tail.PropagateTail(splitNarrow ? smoothBackground : (IEnumerable<LinearTerm>)el.Nonlinear?.Background ?? faTail.LinearBackground ?? new List<LinearTerm>(), (m, dE) => AddLoss(rec, m, dE));
                    rec.Notes.Add("delayed-light tail: it crosses the fibre's dispersion and loss, not its rate-equation gain");
                }
                else if (tail != null && el.Active is BeamSplitterElement bsTail && bsTail.HasGlass && !actx.InGraph)
                {
                    // a Sequential splitter's glass moves the main field's frame: the tail must cross the same glass (Branched: GraphExecutor.ScaleTail)
                    tail.PropagateTail(bsTail.GlassOn(st.InputPort ?? bsTail.MainInput, bsTail.ContinuingPort), (m, dE) => AddLoss(rec, m, dE));
                    rec.Notes.Add("delayed-light tail: it crosses the splitter's glass of the continuing port; the splitting ratio acts on the main field only");
                }
                else if (tail != null) rec.Notes.Add("delayed-light tail: this active element acts on the main field only; the tail passes through its Pre/Post linear terms");
                own += actx.Own;
                rec.Terms.Add(el.Active.Description);
                foreach (var kv in actx.Byproducts)
                {
                    rec.Byproducts[kv.Key] = PulseMetrics.Summarize(kv.Value);
                    string key = el.Id + "#" + kv.Key;
                    res.At[key] = kv.Value;
                    res.Snapshots.Add(Snapshot(key, kv.Value, snapPoints));
                }
                if (pulse.Profile != null && pulse.Profile.Origin == el.Id)
                {
                    // the reported radius: weighted by the pulse's spectrum bin by bin (as the beamProfile instrument), not by the band of each stored frequency
                    var (bx, by) = Transverse.TransverseOps.SecondMomentRadius(pulse.Profile, pulse);
                    rec.BeamRadiusXM = bx; rec.BeamRadiusYM = by;
                    try { rec.BeamQualityM2 = Transverse.TransverseOps.BeamQuality(pulse.Profile, pulse); } catch { }   // weighted the same way
                }
            }
            else if (el.Nonlinear != null)
            {
                var seg = splitNarrow ? el.Nonlinear.WithBackground(smoothBackground) : el.Nonlinear;
                if (carriedIn != null && seg.BeamFromTracking)
                {
                    seg = seg.WithBeam(CarriedBeam.Inside(el, carriedIn).ToModel(seg.TrackedIndex));
                    rec.Notes.Add("beam: the Kerr-lensed beam carried from '" + path.CarriedBeamFrom + "' (" + carriedIn.Describe() + " at the entrance), not the compile-time tracked beam");
                }
                var grid = pulse.Grid;
                double eBefore = pulse.TotalEnergyJ();
                if (!seg.Medium.ReplaceKerr && seg.Medium.N2 > 0)
                {
                    double lam = 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / grid.ReportOmega, n0 = seg.Material.IndexAt(grid.ReportOmega);
                    double n2Seen = seg.Medium.SelfFocusingN2(pulse);   // cubic crystals: n2 of the polarisation (WP fix-8a)
                    if (!(n2Seen > 0))
                    {
                        // sigma > 2 makes n2 [1 - (sigma / 2) sin^2 2 beta] negative along some directions: the beam defocuses, there is no critical power
                        rec.CriticalPowerRatio = 0;
                        res.Flag("defocusingPolarisation", el.Id, n2Seen, 0, string.Format(CultureInfo.InvariantCulture, "Element '{0}': the Kerr index n2 seen by this polarisation is {1:G3} m^2/W (not positive) in this cubic crystal: the pulse defocuses, so there is no critical power for self-focusing and criticalPowerRatio is reported as 0. Rotate the crystal or the polarisation if self-focusing matters.", el.Id, n2Seen));
                    }
                    else
                    {
                        double pcr = PhysicalConstants.CriticalPowerFactor * lam * lam / (8 * Math.PI * n0 * n2Seen);
                        rec.CriticalPowerRatio = PulseMetrics.TemporalPower(pulse).Max() / pcr;
                        if (rec.CriticalPowerRatio > 0.3 && seg.KerrLens == null)
                            res.Flag("criticalPower", el.Id, rec.CriticalPowerRatio, 0.3, string.Format(CultureInfo.InvariantCulture, "Element '{0}': peak power is {1:G3} x the critical power for self-focusing; spatial effects (Kerr lensing, filamentation) are not modelled in 1-D -- use \"transverse\": {{\"model\": \"radial\"}} on this element.", el.Id, rec.CriticalPowerRatio));
                    }
                }
                double lensPowerBefore = 0;
                if (seg.KerrLens != null && seg.Beam is GaussianBeam gb0)
                {
                    // self-focusing of the 1-D beam: thin Kerr lenses of the power at the entry (Physics/KerrLens.cs)
                    var pw = PulseMetrics.TemporalPower(pulse);
                    lensPowerBefore = KerrLens.EffectivePowerW(pw, seg.KerrLens);
                    var lensed = KerrLens.Integrate(gb0, seg.Medium.SelfFocusingN2(pulse), seg.Material.IndexAt(grid.CarrierOmega), lensPowerBefore, seg.LengthM, KerrLens.LensFactor(seg.KerrLensModel), out double collapseAt, out KerrLensExit lensExit);
                    rec.Values["kerrLensPowerW"] = lensPowerBefore;
                    rec.Values["kerrLensExitRadiusXM"] = lensed.RadiusX(seg.LengthM); rec.Values["kerrLensExitRadiusYM"] = lensed.RadiusY(seg.LengthM);
                    // the lensed beam goes on to the later elements (beam tracking on); with a beam of the element's own, its lens acts on the arriving beam
                    string carry;
                    if (el.BeamIn == null || el.BeamOut == null) carry = "the beam leaving the element is not carried to later elements (no tracked beam)";
                    else if (!double.IsNaN(collapseAt)) { carry = "the collapsed beam is not carried to later elements (they use the compile-time tracked beam)"; endCarried = true; }
                    else if (!(lensPowerBefore > 0)) carry = "no power, no lens: the later elements keep the beam that entered";
                    else if (seg.BeamFromTracking)
                    {
                        carriedOut = CarriedBeam.AfterKerrLens(el, carriedIn, lensExit, seg.TrackedIndex); lensedHere = true;
                        carry = "the beam leaving the element (" + carriedOut.Describe() + ") is carried to the later elements";
                    }
                    else
                    {
                        var arriving = carriedIn ?? el.BeamIn;
                        carriedOut = CarriedBeam.AfterKerrLensMatrix(el, arriving, lensExit); lensedHere = true;
                        carry = string.Format(CultureInfo.InvariantCulture, "the Kerr lens of this element's own beam (w = {0:G4} um) acts on the beam that arrives ({1}); the beam leaving ({2}) is carried to the later elements", seg.Beam.RadiusX(0) * 1e6, arriving.Describe(), carriedOut.Describe());
                    }
                    rec.Notes.Add(string.Format(CultureInfo.InvariantCulture, "kerrLens ({0}, {1}): P = {2:G4} W; beam radius {3:G4} -> {4:G4} um (x) at the exit; {5}", seg.KerrLens, seg.KerrLensModel, lensPowerBefore, seg.Beam.RadiusX(seg.LengthM) * 1e6, lensed.RadiusX(seg.LengthM) * 1e6, carry));
                    if (!double.IsNaN(collapseAt))
                        res.Flag("kerrLensCollapse", el.Id, collapseAt, seg.LengthM, string.Format(CultureInfo.InvariantCulture, "Element '{0}': the Kerr lens collapses the beam at z = {1:G4} m (P above the critical power of the model); the 1-D result after that point is not meaningful -- use \"transverse\" on this element.", el.Id, collapseAt));
                    seg = seg.WithBeam(lensed);
                }
                seg = DropNegligiblePlasma(seg, pulse, rec);
                foreach (var tv in seg.Medium.ExtraResponses.OfType<TimeVaryingIndexResponse>())
                {
                    string why = tv.ValidityWarning(grid.Time, PulseMetrics.TemporalPower(pulse), arrival, grid.ReportOmega, 3 * RmsSpectralWidth(pulse), seg.LengthM, seg.CarrierResolved);
                    if (why != null) { string w = "Element '" + el.Id + "' (time-varying index): " + why + "."; if (!res.Warnings.Contains(w)) res.Warnings.Add(w); }
                }
                var stats = new StepStatistics();
                var plasma = PersistingPlasma(seg.Medium);
                if (PopulationResponse.Persisting(seg.Medium) || plasma != null) stats.AcceptedZ = new List<double> { 0.0 };
                double lowFraction = double.NaN, inputNonPositive = 0;
                var pulseBefore = pulse;
                double tauEl = seg.Background.Sum(b => b.GroupDelayAt(grid.FrameOmega));
                var zs = ZSnapshotSink.For(cr, el, seg.LengthM, res); st.ZSnap = zs;
                double bookedBefore = rec.LossJ.Values.Sum();
                PopulationResponse.ResetAll(seg.Medium);   // the population states and their ledger start afresh at every pass
                plasma?.Persistence.BeginPass(plasma, null, grid.Time, arrival, grid.ReportOmega);
                pulse = seg.CarrierResolved
                    ? PropagateField(cr, pulse, seg, arrival, tauEl, el.Id, stats, rec, prog, zs, st.Thz, el.Thz)
                    : PropagateEnvelope(cr, pulse, seg, AxisOf(grid), arrival, tauEl, el.Id, stats, prog, out lowFraction, out inputNonPositive, zs);
                foreach (var pop in PopulationResponse.In(seg.Medium)) pop.Freeze(stats.AcceptedZ);
                plasma?.Persistence.Freeze(stats.AcceptedZ);
                if (inputNonPositive > 0) AddLoss(rec, "spectrum at non-positive frequency", inputNonPositive);   // input light at omega <= 0 that the medium blocks (no index there)
                if (seg.CarrierResolved) WarnCoarseBirthPhase(res, el.Id, seg, rec);
                if (seg.CarrierResolved && !seg.Medium.EnableSelfSteepening && 3 * LowestLitOmega(pulseBefore) < pulseBefore.Grid.OmegaCenter + pulseBefore.Grid.N / 2 * pulseBefore.Grid.DOmega)
                    res.Flag("harmonicDriveWithoutSteepening", el.Id, 1.0 / 3.0, 1.0, string.Format(CultureInfo.InvariantCulture, "Element '{0}': the carrier-resolved solver runs with selfSteepening off and the third harmonic lies inside the grid: every frequency is driven with the prefactor omega0 / c, so the third harmonic is a third of its physical value. Set physics.selfSteepening to true when harmonics matter.", el.Id));
                // the field path books what leaves the band (harmonics, low frequencies, input at omega <= 0) itself: that is not numerical
                // error (WP P11: it was booked twice, once by name and once again as 'numerical')
                eBefore -= rec.LossJ.Values.Sum() - bookedBefore;
                if (lensPowerBefore > 0)
                {
                    double pAfter = KerrLens.EffectivePowerW(PulseMetrics.TemporalPower(pulse), seg.KerrLens);
                    if (Math.Abs(pAfter / lensPowerBefore - 1) > 0.2)
                        res.Warnings.Add(string.Format(CultureInfo.InvariantCulture, "Element '{0}': the {1} power changed from {2:G3} to {3:G3} W inside the element, but the Kerr lens used the entry power; split the element in shorter parts for an accurate lens.", el.Id, seg.KerrLens == "peak" ? "peak" : "pulse-weighted", lensPowerBefore, pAfter));
                }
                foreach (var b in seg.Background) { var d = Reported(b, grid); own += d; rec.Terms.Add(b.Description); }
                tail?.PropagateTail(seg.Background, (m, dE) => AddLoss(rec, m, dE));
                if (tail != null && cr.Run.Grid.TailCrossPhase && !seg.CarrierResolved && !seg.Medium.ReplaceKerr && seg.Medium.N2 > 0 && ReferenceEquals(pulseBefore.Grid, pulse.Grid))
                {
                    double inv = 0; int ns = 100;
                    for (int k = 0; k < ns; k++) inv += seg.LengthM / ns / seg.Beam.EffectiveArea(seg.LengthM * (k + 0.5) / ns);
                    tail.CrossPhase(pulseBefore, pulse, grid.ReportOmega / PhysicalConstants.SpeedOfLightMPerS * seg.Medium.N2 * inv);
                }
                double eAfter = pulse.TotalEnergyJ();
                // energy change inside a nonlinear segment: absorption if the medium absorbs (linear attenuation or a response that may
                // absorb); otherwise the time-varying index (a real Delta n(t)), Raman (energy given to the medium) and solver error
                bool absorbs = seg.Background.Any(b => b.Mechanism == "absorption");
                // WP P11: the envelope solver projects the nonlinear drive onto omega > 0 (EnvelopeProblem), so nothing is dropped at
                // omega <= 0 any more (before, that light was lost and booked as 'spectrum at non-positive frequency'); the model is at its edge
                if (lowFraction > 1e-7)
                {
                    string msg = string.Format(CultureInfo.InvariantCulture, "Element '{0}': nonlinear broadening reached zero frequency; {1:G3} of the output energy lies below half the carrier frequency. The element propagated the positive-frequency (analytic-signal) equation, which keeps that energy, but it leaves out the third harmonic and the coupling to the conjugate field, and the result depends on how the light near zero frequency is modelled (for 10 fs at 2 um and B = 3 the projection alone moves |A|^2 by 6 % of the peak against the envelope formula); compare with physics.fieldMode \"carrier\" (with the medium's dispersion) before relying on the shape.", el.Id, lowFraction);
                    res.Flag("zeroFrequency", el.Id, lowFraction, 1e-7, msg);
                    rec.Notes.Add("the spectrum reached zero frequency: nonlinear drive projected onto omega > 0 (positive-frequency equation), no energy dropped");
                }
                double segLost = eBefore - eAfter;
                // user populations (Physics/UserPopulation.cs): their share of the change is booked as "population <label>: absorbed"
                if (PopulationResponse.In(seg.Medium).Count > 0)
                    segLost = PopulationResponse.Book(seg.Medium, segLost, seg.LengthM, absorbs || PopulationResponse.OthersTakeEnergy(seg.Medium), (mech, dE) => AddLoss(rec, mech, dE), rec.Values, rec.Notes);
                AddLoss(rec, seg.Medium.EnergyMechanism(absorbs), segLost);
                rec.Steps = stats; rec.BIntegralRad = stats.BIntegralRad;
                if (!seg.CarrierResolved && stats.BIntegralRad > 0)
                {
                    // the stepper weights the index change by power at every step (CPU envelope); otherwise (GPU) estimate it from the entry and exit
                    // shapes for an instantaneous Kerr response: sum P^2 / (sum P max P), exact for a pulse whose shape does not change
                    if (!double.IsNaN(stats.BIntegralPulseAveragedRad)) rec.BIntegralPulseAveragedRad = stats.BIntegralPulseAveragedRad;
                    else
                    {
                        rec.BIntegralPulseAveragedRad = stats.BIntegralRad * 0.5 * (KerrShapeFactor(pulseBefore) + KerrShapeFactor(pulse));
                        rec.Notes.Add("pulse-averaged B-integral estimated from the entry and exit pulse shapes (instantaneous Kerr response); the stepper did not report it");
                    }
                    rec.BIntegralBeamAveragedRad = 0.5 * rec.BIntegralPulseAveragedRad;   // Gaussian beam: int I^2 dA / int I dA = I0 / 2
                }
                foreach (var rr in seg.Medium.ExtraResponses.OfType<IReportingResponse>()) rr.Report(rec.Values);
                foreach (var wr in seg.Medium.ExtraResponses.OfType<IWarningResponse>())
                    foreach (var w in wr.RunWarnings) { string msg = "Element '" + el.Id + "': " + w + "."; if (!res.Warnings.Contains(msg)) res.Warnings.Add(msg); }
                double minA = double.PositiveInfinity;
                for (int k = 0; k <= 200; k++) minA = Math.Min(minA, seg.Beam.EffectiveArea(seg.LengthM * k / 200.0));
                rec.PeakIntensityWPerM2 = Math.Max(Results.PulseMetrics.TemporalPower(pulse).Max(), 0) / minA;
                foreach (var n in stats.Notes) rec.Notes.Add(n);
                foreach (var w in stats.Warnings) { string msg = "Element '" + el.Id + "': " + w + "."; if (!res.Warnings.Contains(msg)) res.Warnings.Add(msg); }
            }
            if (splitNarrow) pulse = ApplyLinear(tail, pulse, narrowHalf, AxisOf(pulse.Grid), rec, ref own, AxisOf, cr.Run.Grid.TailExactSteps);
            var post = el.Post;
            if (carriedIn != null && post.Any(t => t is Optics.GhostTerm))
            {
                // the ghosts' overlap with the Kerr-lensed beam that arrives (the window's satellite table stays the compile-time one)
                bool followed = false;
                post = post.Select(t =>
                {
                    if (t is Optics.GhostTerm gh && gh.OverlapFor?.Invoke(carriedIn) is double[] o) { followed = true; return (LinearTerm)gh.WithOverlap(o); }
                    return t;
                }).ToList();
                if (followed) rec.Notes.Add("ghosts: the overlap is that of the Kerr-lensed beam carried from '" + path.CarriedBeamFrom + "'");
            }
            pulse = ApplyWithSegments(pulse, post, true);
            if (shOut != null)
            {
                foreach (var kv in shOut)
                {
                    rec.Byproducts[kv.Key] = PulseMetrics.Summarize(kv.Value);
                    string key = el.Id + "#" + kv.Key;
                    res.At[key] = kv.Value;
                    res.Snapshots.Add(Snapshot(key, kv.Value, snapPoints));
                }
                st.LastOutputs = st.LastOutputs == null ? shOut : st.LastOutputs.Concat(shOut).ToDictionary(x => x.Key, x => x.Value, StringComparer.OrdinalIgnoreCase);
            }
            rec.BIntegralRad += faceB;
            if (faceB != 0)   // a negative n2 gives a negative B: the pulse-averaged values are summed with their sign
            {
                rec.BIntegralPulseAveragedRad = (double.IsNaN(rec.BIntegralPulseAveragedRad) ? 0 : rec.BIntegralPulseAveragedRad) + faceBAvg;
                rec.BIntegralBeamAveragedRad = 0.5 * rec.BIntegralPulseAveragedRad;   // Gaussian beam: int I^2 dA / int I dA = I0 / 2
            }
            // a carried THz field crosses an element that does not propagate it (a carrier-resolved one has taken it in PropagateField)
            if (st.Thz != null && !(el.Nonlinear?.CarrierResolved ?? false)) st.Thz.Apply(el.Thz, rec, own.FrameDelayS, res.Warnings);
            st.ZSnap?.Finish(rec, pulse); st.ZSnap = null;
            if (tail != null && !ReferenceEquals(pulse.Grid, tail.Main))
            {
                res.Warnings.Add(string.Format(CultureInfo.InvariantCulture, "Element '{0}' changed the grid or carrier: the delayed-light tail ({1:G3} J) is dropped from here on.", el.Id, tail.TailEnergyJ));
                tail = null; st.Tail = null;
            }

            // a carried transverse profile goes stale through elements that propagate without knowing about it (or whose curved faces focus the
            // tracked beam only): the next spatial element rescales it from the tracked beam, which includes the faces
            bool curvedFaces = el.Faces != null && el.Faces.Curved;
            if (pulse.Profile != null && pulse.Profile.Exact && !(el.Active?.TransverseAware ?? false) && (el.LengthM > 0 || curvedFaces))
            {
                var q = pulse.WithSpectrum(pulse.Ax, pulse.Ay);
                q.Profile = pulse.Profile.Clone(); q.Profile.Exact = false;
                pulse = q;
                rec.Notes.Add((el.LengthM > 0 ? "1-D element with length" : "1-D element with curved faces") + ": the transverse profile carried from '" + q.Profile.Origin + "' will be rescaled (not propagated) at the next spatial element, from the tracked beam, which includes the faces");
            }

            // readings integrate the beam from the carried profile: not after a 1-D element that reshapes the spectrum independently of it
            if (pulse.Profile != null && pulse.Profile.Stale == null && pulse.Profile.Origin != el.Id && !(el.Active?.TransverseAware ?? false))
            {
                double b = pulse.Profile.BOutsideRad + Math.Abs(rec.BIntegralRad);
                string why = el.Type.IndexOf("fiber", StringComparison.OrdinalIgnoreCase) >= 0 ? "the fibre '" + el.Id + "' (its own mode)"
                    : el.Active is Crystals.CrystalElement ? "the 1-D crystal '" + el.Id + "'"
                    : b > StaleProfileBRad ? "1-D elements that added more than " + StaleProfileBRad.ToString(CultureInfo.InvariantCulture) + " rad of B-integral, up to '" + el.Id + "'" : null;
                if (why != null || b != pulse.Profile.BOutsideRad)
                {
                    var q = pulse.WithSpectrum(pulse.Ax, pulse.Ay);
                    q.Profile = pulse.Profile.Clone(); q.Profile.BOutsideRad = b; q.Profile.Stale = why;
                    pulse = q;
                    if (why != null) rec.Notes.Add("time-domain readings from here use the collapsed field, not the beam: the transverse profile was made before " + why);
                }
            }

            bool carrierChanged = Math.Abs(pulse.Grid.CarrierOmega - omegaIn) > 1e-3 * omegaIn;
            arrival += own.GroupDelayS;
            path.Add(own);
            if (carrierChanged)
            {
                system = new DispersionPoint();
                rec.Notes.Add(string.Format(CultureInfo.InvariantCulture, "carrier changed {0:F2} -> {1:F2} nm: system dispersion is accumulated afresh from here (new field)",
                    2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / omegaIn * 1e9, 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / pulse.Grid.CarrierOmega * 1e9));
            }
            else system += own;
            cumLen += el.LengthM;
            cumB += rec.BIntegralRad;
            rec.Own = own; rec.System = system; rec.ArrivalS = arrival; rec.CumulativeLengthM = cumLen; rec.CumulativeBIntegralRad = cumB;
            rec.EnergyOutJ = pulse.TotalEnergyJ();
            rec.Out = PulseMetrics.Summarize(pulse);
            rec.CarrierWavelengthM = 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / pulse.Grid.ReportOmega;
            foreach (var kv in el.ReportedValues) rec.Values[kv.Key] = kv.Value;
            if (el.Faces != null && el.Faces.Tilted) rec.Values["faceDeviationRad"] = el.Faces.DeviationRad;   // tilted faces / wedge / prism (docs/reference/components.md#faces)
            if (el.BeamOut != null && carriedIn != null && !lensedHere && !endCarried)
            {
                carriedOut = CarriedBeam.Through(el, carriedIn, out string why);
                if (carriedOut == null) rec.Notes.Add("beam tracking: " + why + " (from '" + path.CarriedBeamFrom + "')");
                else if (el.Active is Crystals.CrystalElement || el.Active is Gain.GainElement || el.Active is Gain.AmplifierElement)
                    rec.Notes.Add("beam tracking: the Kerr-lensed beam carried from '" + path.CarriedBeamFrom + "' passes this element by its ray matrix; the element works with it unless it has a beam (or modeRadiusM) of its own");
                else if (el.Active != null && !(el.Active is Transverse.SpatialBulkElement sbc && sbc.BeamFromTracking)) rec.Notes.Add("beam tracking: the Kerr-lensed beam carried from '" + path.CarriedBeamFrom + "' passes this element by its ray matrix; the element itself works with its compile-time beam");
            }
            if (!double.IsNaN(thermalBulgeRadius) && el.BeamOut != null)
            {
                // a convex mirror: f = -R cos(theta) / 2 in the plane of incidence, -R / (2 cos(theta)) across it
                if (carriedOut == null) carriedOut = (carriedIn == null ? el.BeamOut : CarriedBeam.Through(el, carriedIn, out _) ?? el.BeamOut).Clone();
                double ft = -thermalBulgeRadius * Math.Cos(thermalTheta) / 2, fs = -thermalBulgeRadius / (2 * Math.Cos(thermalTheta));
                bool tangentialX = Math.Abs(thermalBasis[2]) >= Math.Abs(thermalBasis[3]);
                carriedOut.Lens(tangentialX ? ft : fs, tangentialX ? fs : ft);
                lensedHere = true;
                rec.Notes.Add("thermal bulge: the beam leaving is the tracked one behind a convex mirror of radius " + thermalBulgeRadius.ToString("G4", CultureInfo.InvariantCulture) + " m; it is carried to the later elements (as a lensed beam)");
            }
            var beamOut = carriedOut ?? el.BeamOut;
            if (carriedOut != null) res.CarriedBeams[el.Id] = carriedOut;
            if (el.BeamOut != null)
            {
                // Gaussian beam tracking: 1/e^2 radii and wavefront curvature at the exit (the carried Kerr-lensed beam when there is one)
                rec.Values["trackedBeamRadiusXM"] = beamOut.RadiusX; rec.Values["trackedBeamRadiusYM"] = beamOut.RadiusY;
                rec.Values["trackedCurvatureXM"] = beamOut.CurvatureX; rec.Values["trackedCurvatureYM"] = beamOut.CurvatureY;
                if (double.IsNaN(rec.BeamRadiusXM)) { rec.BeamRadiusXM = beamOut.RadiusX; rec.BeamRadiusYM = beamOut.RadiusY; }
                Optics.Couplings.Report(beamOut, pulse, rec.Values);
            }
            if (el.Surface != null && !double.IsNaN(el.Surface.BeamRadiusXM))
            {
                double wx = el.Surface.BeamRadiusXM, wy = double.IsNaN(el.Surface.BeamRadiusYM) ? wx : el.Surface.BeamRadiusYM;
                double eSurf = Math.Max(rec.EnergyInJ, rec.EnergyOutJ);
                rec.PeakFluenceJPerM2 = 2 * eSurf / (Math.PI * wx * wy);
                rec.PeakIntensityWPerM2 = 2 * Math.Max(PulseMetrics.TemporalPower(pulse).Max(), 0) / (Math.PI * wx * wy);
            }
            if (el.Surface?.Lidt != null && !double.IsNaN(rec.PeakFluenceJPerM2))
            {
                double tau = PulseMetrics.Fwhm(pulse.Grid.Time, PulseMetrics.TemporalPower(pulse));
                rec.LidtFluenceJPerM2 = el.Surface.Lidt.FluenceAt(double.IsNaN(tau) ? 1e-12 : tau);
                rec.LidtMargin = rec.LidtFluenceJPerM2 / rec.PeakFluenceJPerM2;
                if (rec.LidtMargin < 1) res.Flag("lidt", el.Id, rec.LidtMargin, 1, string.Format(CultureInfo.InvariantCulture, "Element '{0}': peak fluence {1:G3} J/cm^2 exceeds the scaled LIDT {2:G3} J/cm^2.", el.Id, rec.PeakFluenceJPerM2 * 1e-4, rec.LidtFluenceJPerM2 * 1e-4));
            }
            if (rec.Out.EdgeEnergyFraction > 1e-3 && cr.Run?.Pulse?.IsCw != true)
            {
                string w = string.Format(CultureInfo.InvariantCulture, "After element '{0}' {1:P2} of the energy is near the time-window edge (wrap-around likely).", el.Id, rec.Out.EdgeEnergyFraction);
                res.Flag("windowEdge", el.Id, rec.Out.EdgeEnergyFraction, 1e-3, w);
            }
            if (rec.OutsideDataFraction > 1e-3)
                rec.Notes.Add(string.Format(CultureInfo.InvariantCulture, "{0:P2} of the spectral energy lies outside the sampled data range (extrapolated dispersion)", rec.OutsideDataFraction));
            foreach (var w in rec.TermWarnings) { string msg = "Element '" + el.Id + "': " + w; if (!res.Warnings.Contains(msg)) res.Warnings.Add(msg); }
            res.Records.Add(rec);
            if (el.Probe) res.Snapshots.Add(Snapshot(el.Id, pulse, snapPoints));
            res.At[el.Id] = pulse;
            res.LastOut[el.Id] = rec.Out;
            if (st.KeepProfiles != null)
            {
                // drop the earlier elements' profiles nothing reads (a copy of the pulse without it replaces the stored one); one still shared
                // with the current pulse waits until the beam has moved on
                for (int k = st.Pending.Count - 1; k >= 0; k--)
                {
                    string id = st.Pending[k];
                    if (!res.At.TryGetValue(id, out var prev) || prev.Profile == null) { st.Pending.RemoveAt(k); continue; }
                    if (ReferenceEquals(prev.Profile, pulse.Profile)) continue;
                    res.At[id] = new PulseField(prev.Grid, prev.Ax, prev.Ay, prev.RepRateHz);
                    res.ProfileDropped.Add(id);
                    st.Pending.RemoveAt(k);
                }
                if (!st.KeepProfiles.Contains(el.Id)) st.Pending.Add(el.Id);
            }
            if (tail != null && tailKeys.Contains(el.Id)) res.TailAt[el.Id] = tail.TailField(pulse.RepRateHz);
            progress?.Invoke(el.Id, ei, count, 1.0);
            if (el.BeamOut != null)
            {
                path.Beam = beamOut;
                // diffraction of a carried profile holds the Gouy phase already; a tracked beam has it only here
                if (pulse.Profile == null && el.BeamIn != null) path.PhaseRad += carriedOut != null ? carriedOut.GouyRad - (carriedIn ?? el.BeamIn).GouyRad : el.BeamOut.GouyRad - el.BeamIn.GouyRad;
                if (carriedOut != null || carriedIn != null) { path.CarriedBeam = carriedOut; if (lensedHere) path.CarriedBeamFrom = el.Id; }
            }
            path.ArrivalS = arrival; path.CumulativeLengthM = cumLen; path.CumulativeBIntegralRad = cumB; path.System = system;
            return pulse;
        }

        /// <summary>
        /// Run the run spec's instruments on the pulses recorded in the result (<c>res</c>) (<c>res.At</c>: "input", element
        /// ids, "end"), apply each instrument's sampling, filter and detector, and let plugins post-process the readings.
        /// Used after a forward run and by run modes that produce the pulses differently (e.g. backward propagation).
        /// </summary>
        private static readonly HashSet<string> TailLinearInstruments = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "energyMeter", "powerMeter", "spectrometer", "scope", "photodiode", "contrast", "polarimeter", "crossCorrelator" };

        public static void MeasureInstruments(CompiledRun cr, RunResult res, CancellationToken cancel = default)
        {
            // instruments (names are unique: a repeated name gets _2, _3, ...)
            var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var ispec0 in cr.Run.Instruments)
            {
                cancel.ThrowIfCancellationRequested();
                var ispec = ispec0;
                string at = ispec.GetString("at", "end").Replace(':', '#');
                try { ispec = Instruments.InstrumentDevice.ResolveDetector(ispec, cr.Run); }
                catch (Exception ex) when (!(ex is OperationCanceledException)) { res.Warnings.Add("Instrument " + ispec.GetString("kind", "?") + " at " + at + ": " + ex.Message); continue; }
                if (!res.At.TryGetValue(at, out var p)) { res.Warnings.Add("Instrument at \"" + at + "\": no pulse recorded there."); continue; }
                try
                {
                    var inst = Instruments.InstrumentFactory.Create(ispec);
                    var ctx = new Instruments.InstrumentContext { Pulse = p, Location = at, Run = res, Spec = ispec, Registry = cr.Registry, BaseDirectory = cr.Run?.BaseDirectory };
                    string baseName = ispec.GetString("name", inst.Kind + (at == "end" ? "" : "_" + RunResult.Sanitize(at)));
                    string name = baseName;
                    for (int k = 2; !usedNames.Add(RunResult.Sanitize(name)); k++) name = baseName + "_" + k;
                    if (name != baseName)
                    {
                        if (ispec.Has("name")) res.Warnings.Add("Instrument name \"" + baseName + "\" is used more than once: this one is reported as \"" + name + "\".");
                        else res.Notes.Add("Instrument " + inst.Kind + " at " + at + " is reported as \"" + name + "\" (another unnamed " + inst.Kind + " is there; give each a \"name\").");
                    }
                    var outp = new Instruments.InstrumentOutput { Name = name, Kind = inst.Kind, Location = at };
                    if (res.TailLedger != null && res.TailAt.TryGetValue(at, out var tailField) && ReferenceEquals(p.Grid, res.TailLedger.Main))
                    {
                        if (TailLinearInstruments.Contains(inst.Kind))
                        {
                            ctx.Pulse = res.TailLedger.Composite(p, tailField);
                            if (inst.Kind == "crossCorrelator") ctx.GatePulse = res.TailLedger.EmbedMain(p);
                            outp.Notes.Add(inst.Kind == "crossCorrelator"
                                ? "delayed-light tail included in the probe channel; the SHG gate is made from the main field only"
                                : "delayed-light tail included (main + tail on the long grid)");
                        }
                        else outp.Notes.Add("nonlinear instrument: the delayed-light tail is not included (main field only)");
                    }
                    var sampling = ispec.GetObject("sampling");
                    if (sampling != null)
                    {
                        if (Instruments.Sampling.IsImaging(inst.Kind)) outp.Notes.Add("\"sampling\" is ignored by imaging instruments (they have their own plane: propagateM, focalLengthM)");
                        else ctx.Pulse = Instruments.Sampling.Apply(ctx, sampling, outp);
                    }
                    ctx.Pulse = Instruments.InstrumentDevice.ApplyFilter(ctx, outp);
                    if (ctx.GatePulse != null && !ReferenceEquals(ctx.GatePulse.Grid, ctx.Pulse.Grid)) { ctx.GatePulse = null; outp.Notes.Add("sampling changed the grid: the gate is made from the composite field"); }
                    inst.Measure(ctx, outp);
                    Instruments.InstrumentDevice.ApplyAxis(ispec, outp);
                    Instruments.InstrumentDevice.ApplyDetector(ispec, outp);
                    outp.Settings = Instruments.InstrumentDevice.Settings(ispec, inst.Kind);
                    res.Instruments.Add(outp);
                    // recorded data: compare the reading with the measurement (on the measured axis, its range and resolution)
                    if (ispec.TryGet("measured", out var measured) && measured != null && !measured.IsNull)
                    {
                        try { res.Comparisons.Add(Measured.Measurements.Compare(outp, measured, cr.Run?.BaseDirectory)); }
                        catch (Exception ex) when (!(ex is OperationCanceledException)) { res.Warnings.Add("Instrument " + outp.Name + ": measured data not compared: " + ex.Message); }
                    }
                    // plugins post-process the reading (e.g. compare it with recorded data)
                    var hooks = Plugins.PluginManager.Hooks;
                    foreach (var h in hooks)
                    {
                        if (!h.Keys.Any(k => ispec.Has(k))) continue;
                        try { h.AfterMeasure(new Plugins.InstrumentHookContext { Output = outp, Spec = ispec, Result = res, Compiled = cr }); }
                        catch (Exception ex) when (!(ex is OperationCanceledException)) { res.Warnings.Add("Instrument " + outp.Name + ": " + string.Join("/", h.Keys) + " not processed: " + ex.Message); }
                    }
                }
                catch (Exception ex) when (!(ex is OperationCanceledException))
                {
                    res.Warnings.Add("Instrument " + ispec.GetString("kind", "?") + " at " + at + " failed: " + ex.Message);
                }
            }
        }

        /// <summary>
        /// A grid for the elements from <paramref name="fromIndex"/> on, sized from the actual pulse (its spectrum,
        /// the remaining group-delay spread and nonlinearity) and related to the pulse's grid by powers of two, so
        /// <see cref="GridResampler"/> moves the pulse onto it exactly.
        /// </summary>
        public static FrequencyGrid PlanDownstreamGrid(CompiledRun cr, PulseField p, int fromIndex, List<string> notes)
        {
            var run = cr.Run; var g = p.Grid;
            var rest = cr.Elements.Skip(fromIndex).Where(x => x.Enabled).ToList();
            var tau = rest.Select(x => (Func<double, double>)x.GroupDelayAt).ToList();
            bool anyNl = rest.Any(x => x.Nonlinear != null || x.Active != null || x.FaceSegments.Any(f => !f.Segment.TimeOnly && !f.Segment.ThermalOnly));
            double pk = PulseMetrics.TemporalPower(p).Max(), k0 = g.CarrierOmega / PhysicalConstants.SpeedOfLightMPerS, bEst = 0;
            foreach (var x in rest)
            {
                foreach (var fsl in x.FaceSegments) { double bs = fsl.Segment.BPerW(p); if (bs > 0) bEst += bs * pk; }
                foreach (var fsl in x.PassSegments) { double bs = fsl.Segment.BPerW(p); if (bs > 0) bEst += bs * Math.Max(1, fsl.Crossings) * pk; }
            }
            foreach (var x in rest.Where(x => x.Nonlinear != null && !x.Nonlinear.Medium.ReplaceKerr))
            {
                bEst += k0 * Compiler.KerrPathEstimate(x.Nonlinear, pk, 50);
            }
            double margin = double.IsNaN(run.Grid.SpectralMargin) ? (anyNl ? Math.Max(2.0, 1.0 + bEst) : 1.3) : run.Grid.SpectralMargin;
            double window = g.N * g.DTime;
            double fwhmTl = PulseMetrics.Fwhm(g.Time, PulseMetrics.TransformLimitedPower(p));
            var plan = GridPlanner.Plan(p, tau, margin, anyNl ? run.Grid.MinSpanFraction : 0.0, window, g.N, run.Grid.MaxN, true, false,
                double.IsNaN(fwhmTl) ? double.PositiveInfinity : fwhmTl / run.Grid.MinPointsPerFwhm,
                Compiler.SatelliteRoom(rest, run.Grid.SatelliteLevel) + rest.Select(x => GridPlanner.MediumMemoryS(x.Nonlinear?.Medium ?? (x.Active as Transverse.SpatialBulkElement)?.Medium)).DefaultIfEmpty(0).Max(),
                rest.Sum(x => Math.Abs(x.ProgrammedGddS2)));
            double reqW = Math.Max(plan.RequiredWindowS, 1e-15), reqDt = plan.RequiredDtS;
            int a = (int)Math.Ceiling(Math.Log(reqW / window, 2) - 1e-9);
            int b = (int)Math.Floor(Math.Log(reqDt / g.DTime, 2) + 1e-9);
            // keep N within [64, maxN]
            for (int guard = 0; guard < 64; guard++)
            {
                double n = window * Math.Pow(2, a) / (g.DTime * Math.Pow(2, b));
                if (n > run.Grid.MaxN) { b++; continue; }
                if (n < 64) { a++; continue; }
                break;
            }
            // a second harmonic band on the grid (coating chi2): the rest of the system keeps it, so the step is not coarsened (and the window not cut)
            if (g.SecondBandFromRad > 0) { b = Math.Min(b, 0); a = Math.Max(a, 0); }
            if (a == 0 && b == 0) return g;
            var ng = GridResampler.Derive(g, a, b, g.OmegaCenter).WithFrameOf(g);
            notes?.Add(string.Format(CultureInfo.InvariantCulture, "grid re-planned for the rest of the system: N = {0}, window {1:G4} ps, dt {2:G4} fs (carrier {3:F2} nm)",
                ng.N, ng.N * ng.DTime * 1e12, ng.DTime * 1e15, 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / ng.OmegaCenter * 1e9));
            return ng;
        }

        /// <summary>Apply an element's Pre or Post terms: one by one to the main field, or, with a delayed-light ledger,
        /// exactly to main + tail (light moved between the two is booked as "delayed light (tail)" so the loss budget closes).</summary>
        private static PulseField ApplyLinear(TailLedger tail, PulseField p, List<LinearTerm> terms, OmegaAxis axis, ElementRecord rec, ref DispersionPoint own, Func<FrequencyGrid, OmegaAxis> axisOf, bool exactSteps)
        {
            if (terms.Count == 0) return p;
            // x and y shapes differ: a polarisation-mixing term must mix the shapes, so it goes on the full field; every other term takes the ledger's path
            bool mixes(LinearTerm t) => t is JonesTerm;
            bool vector = tail != null && ReferenceEquals(p.Grid, tail.Main) && p.Profile?.DataY != null;
            if (vector && terms.Any(mixes) && !terms.All(mixes))
            {
                for (int i = 0; i < terms.Count;)
                {
                    int j = i; while (j < terms.Count && mixes(terms[j]) == mixes(terms[i])) j++;
                    p = ApplyLinear(tail, p, terms.GetRange(i, j - i), axisOf(p.Grid), rec, ref own, axisOf, exactSteps);
                    i = j;
                }
                return p;
            }
            if (tail == null || !ReferenceEquals(p.Grid, tail.Main) || (vector && terms.Any(mixes)))
            {
                if (tail != null && ReferenceEquals(p.Grid, tail.Main)) tail.PropagateTail(terms, (m, dE) => AddLoss(rec, m, dE));
                foreach (var t in terms) p = ApplyTerm(p, t, axisOf(p.Grid), rec, ref own);
                return p;
            }
            if (!exactSteps && terms.All(t => t.IsSmooth))
            {
                // smooth terms (dispersion, flat loss, bare Fresnel ...): the impulse response is short, so main and tail can be treated
                // separately -- the main field on the main grid, the tail on the long grid -- without the three long FFTs of the exact step
                tail.PropagateTail(terms, (m, dE) => AddLoss(rec, m, dE));
                foreach (var t in terms) p = ApplyTerm(p, t, axisOf(p.Grid), rec, ref own);
                tail.SeparateSteps++;
                return p;
            }
            tail.ExactSteps++;
            double e0 = p.TotalEnergyJ(), booked = 0;
            var q = tail.Apply(p, terms, (m, dE) => { AddLoss(rec, m, dE); booked += dE; });
            AddLoss(rec, "delayed light (tail)", (e0 - q.TotalEnergyJ()) - booked);
            foreach (var t in terms) q = ApplyAngle(q, t, rec);
            foreach (var t in terms)
            {
                var d = Reported(t, p.Grid);
                if (!double.IsNaN(d.GroupDelayS)) own += d;
                rec.Terms.Add(t.Description);
            }
            return q;
        }

        /// <summary>Divide a solver's background into what stays in the solver and half of its narrow lines.</summary>
        private static void SplitNarrow(IEnumerable<LinearTerm> background, out List<LinearTerm> smooth, out List<LinearTerm> narrowHalf)
        {
            smooth = new List<LinearTerm>(); narrowHalf = new List<LinearTerm>();
            foreach (var t in background)
            {
                if (!t.TrySplitNarrow(out var s, out var h)) { smooth.Add(t); continue; }
                if (s != null) smooth.Add(s);
                narrowHalf.Add(h);
            }
        }

        /// <summary>Dispersion of a term as reported: the carrier phase removed from the field is the one at the grid centre (the phase
        /// anchor of <see cref="OmegaAxis"/>); the group delay removed (the frame), the arrival time and the dispersion (GDD, TOD) are those
        /// at the pulse carrier, <see cref="FrequencyGrid.FrameOmega"/> (WP P9).</summary>
        /// <summary>Largest relative change of the conserved quantity (energy, or photon number with self-steepening) of a Kerr-only nonlinear coating
        /// before a warning.</summary>
        internal const double KerrConservationTolerance = 1e-6;

        /// <summary>Sum over omega &gt; 0 of (|Ax|^2 + |Ay|^2) / omega: proportional to the photon number (the constant cancels in ratios).</summary>
        internal static double PhotonNumber(PulseField p)
        {
            double s = 0; var om = p.Grid.OmegaAbsolute;
            for (int i = 0; i < om.Length; i++)
                if (om[i] > 0) s += (p.Ax[i].Real * p.Ax[i].Real + p.Ax[i].Imaginary * p.Ax[i].Imaginary + p.Ay[i].Real * p.Ay[i].Real + p.Ay[i].Imaginary * p.Ay[i].Imaginary) / om[i];
            return s;
        }

        internal static DispersionPoint Reported(LinearTerm t, FrequencyGrid g)
        {
            var d = t.DispersionAt(g.CarrierOmega);
            double w = g.FrameOmega;
            if (w == g.CarrierOmega) return d;
            var r = t.DispersionAt(w);
            d.GroupDelayS = r.GroupDelayS; d.FrameDelayS = r.FrameDelayS; d.GddS2 = r.GddS2; d.TodS3 = r.TodS3;
            return d;
        }

        internal static void AddLoss(ElementRecord rec, string mech, double dE)
        {
            if (Math.Abs(dE) < 1e-30 || Math.Abs(dE) < 1e-12 * Math.Abs(rec.EnergyInJ)) return; // round-off
            rec.LossJ.TryGetValue(mech, out double v);
            rec.LossJ[mech] = v + dE;
        }

        internal static PulseField ApplyTerm(PulseField p, LinearTerm t, OmegaAxis axis, ElementRecord rec, ref DispersionPoint own)
        {
            var grid = p.Grid;
            double e0 = p.TotalEnergyJ();
            var h = t.Evaluate(axis);
            PulseField q;
            if (p.Profile?.DataY != null && !h.IsDiagonal)
            {
                // the x and y shapes differ: a polarisation-mixing term mixes the shapes too -> apply it to the full field
                int n = grid.N, M = p.Profile.Basis.M;
                var ex = Transverse.TransverseOps.Expand(p.Ax, grid.OmegaAbsolute, p.Profile);
                var ey = Transverse.TransverseOps.ExpandY(p.Ay, grid.OmegaAbsolute, p.Profile);
                for (int i = 0; i < n; i++)
                {
                    h.Get(i, out var xx, out var xy, out var yx, out var yy);
                    for (int m = 0; m < M; m++) { int k = m * n + i; var a = ex[k]; var b = ey[k]; ex[k] = xx * a + xy * b; ey[k] = yx * a + yy * b; }
                }
                var (bx, by) = Transverse.TransverseOps.CollapseVector(ex, ey, p.Profile.Basis, grid.OmegaAbsolute, p.Profile.Origin, out var prof);
                prof.Exact = p.Profile.Exact;
                q = new PulseField(grid, bx, by, p.RepRateHz) { Profile = prof };
            }
            else
            {
                h.Apply(p.Ax, p.Ay, out var bx, out var by);
                q = p.WithSpectrum(bx, by);
            }
            AddLoss(rec, t.Mechanism, e0 - q.TotalEnergyJ());
            q = ApplyAngle(q, t, rec);
            var d = Reported(t, grid);
            if (!double.IsNaN(d.GroupDelayS)) own += d;
            rec.Terms.Add(t.Description);
            return q;
        }

        /// <summary>The angle-resolved part of a surface term on the carried profile (Transverse/AngularCoating.cs); its energy change is booked
        /// as "coating".</summary>
        private static PulseField ApplyAngle(PulseField p, LinearTerm t, ElementRecord rec)
        {
            var scalar = t as ScalarizedTerm;
            if (!((scalar?.Inner ?? t) is InterfaceTerm s) || !s.AngleResolved || s.AngleInElement || p.Profile == null) return p;
            var q = Transverse.AngularCoating.Apply(p, s, scalar != null, out string warning, out string note);
            if (warning != null && !rec.TermWarnings.Contains(warning)) { rec.TermWarnings.Add(warning); rec.Notes.Add(warning); }
            if (note != null && !rec.Notes.Contains(note)) rec.Notes.Add(note);
            if (!ReferenceEquals(q, p)) AddLoss(rec, "coating", p.TotalEnergyJ() - q.TotalEnergyJ());
            return q;
        }

        internal static void Combine(IEnumerable<LinearTerm> terms, OmegaAxis axis, out double[] phX, out double[] ampX, out double[] phY, out double[] ampY)
        {
            int n = axis.N;
            phX = new double[n]; ampX = Enumerable.Repeat(1.0, n).ToArray(); phY = null; ampY = null;
            foreach (var t in terms)
            {
                if (!t.TryPhaseAmplitude(axis, out var px, out var ax, out var py, out var ay))
                    throw new InvalidOperationException("Term '" + t.Description + "' mixes polarisations and cannot be part of a nonlinear segment's background.");
                if (py != null && phY == null) { phY = (double[])phX.Clone(); ampY = (double[])ampX.Clone(); }
                for (int i = 0; i < n; i++)
                {
                    if (phY != null) { phY[i] += (py ?? px)[i]; ampY[i] *= (ay ?? ax)[i]; }
                    phX[i] += px[i]; ampX[i] *= ax[i];
                }
            }
        }

        /// <summary>
        /// True when the envelope grid has bins at omega &lt;= 0 that the medium blocks (background amplitude 0) and the output spectrum
        /// actually reaches them: the four lowest positive-frequency live bins hold more than 1e-10 of the output energy. Without the
        /// second condition any energy deficit (the stepper's own error) was reported as "reached zero frequency" (a user's 46-pass
        /// cell warned on pass 1 with a narrow spectrum far from zero frequency).
        /// </summary>
        /// <summary>Leaves a plasma term out of the segment when its bound effect is negligible (<see cref="PlasmaResponse.NegligibleAt"/>),
        /// with a note giving the density bound; otherwise returns the segment unchanged. A user's 46-pass cell with ionising air gaps ran 20x
        /// slower on the CPU (the plasma term had no device form) with no change in the result.</summary>
        internal static NonlinearSegment DropNegligiblePlasma(NonlinearSegment seg, PulseField pulse, ElementRecord rec)
        {
            var pr = seg.Medium.ExtraResponses.OfType<PlasmaResponse>().FirstOrDefault();
            if (pr == null || !pr.SkipNegligible) return seg;
            double minA = double.PositiveInfinity;
            for (int k = 0; k <= 200; k++) minA = Math.Min(minA, seg.Beam.EffectiveArea(seg.LengthM * k / 200.0));
            double pk = PulseMetrics.TemporalPower(pulse).Max(), e = pulse.TotalEnergyJ();
            if (!(pk > 0) || !(minA > 0)) return seg;
            bool negligible = pr.NegligibleAt(pk / minA, e, pk, seg.LengthM, minA, pulse.Grid.ReportOmega, out double rho, out double phase, out double loss);
            rec.Values["ionizationDensityBoundM3"] = rho;
            if (!negligible) return seg;
            rec.Notes.Add(string.Format(CultureInfo.InvariantCulture, "ionization skipped as negligible: at {0} x the entry peak intensity ({1:G3} W/cm^2) the electron density stays below {2:G3} /m^3 (Drude phase < {3:G2} rad, absorbed fraction < {4:G2}); set ionization.skipNegligible false to keep it", PlasmaResponse.NegligibleMargin, pk / minA * 1e-4, rho, phase, loss));
            return seg.WithMedium(seg.Medium.WithoutResponse(pr));
        }

        /// <summary>sum_t P^2 / (sum_t P * max_t P): the power-weighted mean of P over its peak (1/sqrt 2 for a Gaussian).</summary>
        internal static double KerrShapeFactor(PulseField p)
        {
            var pw = PulseMetrics.TemporalPower(p);
            double s1 = 0, s2 = 0, mx = 0;
            foreach (var v in pw) { s1 += v; s2 += v * v; if (v > mx) mx = v; }
            return s1 > 0 && mx > 0 ? s2 / (s1 * mx) : 0;
        }

        /// <summary>WP fix-8a (P13): in carrier-resolved mode the photo-ionisation births of one crest last about 0.25 rad of the cycle (argon,
        /// 10^14 W/cm^2); with S field samples per cycle they sit up to half a sample off the crest and keep extra drift energy, about 110 / S^2
        /// of it (measured: 25 % at S = 21, fieldHarmonic 6; 7 % at fieldHarmonic 12; BirthPhaseTests). Warns when electrons were made and the
        /// excess is above 10 % (S &lt; 33), for rates with a quasi-static limit (ADK, PPT: births at the crests; a cycle-averaged rate such as MPI
        /// has no burst to miss).</summary>
        internal static void WarnCoarseBirthPhase(RunResult res, string id, NonlinearSegment seg, ElementRecord rec)
        {
            if (!rec.Values.TryGetValue("fieldSamplesPerCycle", out double s) || !(s < 33)) return;
            var pl = seg.Medium.ExtraResponses.OfType<PlasmaResponse>().FirstOrDefault(r => r.Channels.Any(ch => BirthPhase.Applies(ch.Rate)) && r.PeakElectronDensityM3 > r.InitialDensityM3 * (1 + 1e-6) && r.PeakElectronDensityM3 > 0);
            if (pl == null) return;
            res.Warnings.Add(string.Format(CultureInfo.InvariantCulture, "Element '{0}': carrier-resolved photo-ionisation with {1:G3} field samples per optical cycle: electrons are born at the crests within about 0.25 rad, so on this grid their birth phase is off by up to half a sample and the drift energy given to the plasma is too high (about {2:P0} too high for argon at 1e14 W/cm^2). Raise physics.fieldHarmonic to 12 or more where the plasma's energy loss matters.", id, s, Math.Min(2.0, 110 / (s * s))));
        }

        internal static bool ReachedZeroFrequency(FrequencyGrid g, double[] ampX, Complex[] ax, Complex[] ay)
        {
            var w = g.OmegaAbsolute; int n = g.N;
            bool dead = false;
            for (int i = 0; i < n && !dead; i++) if (ampX[i] < 1e-12 && w[i] <= 0) dead = true;
            if (!dead) return false;
            var live = new List<int>();
            for (int i = 0; i < n; i++) if (w[i] > 0 && ampX[i] >= 1e-12) live.Add(i);
            live.Sort((a, b) => w[a].CompareTo(w[b]));
            double tot = 0, edge = 0;
            for (int i = 0; i < n; i++) tot += ax[i].Real * ax[i].Real + ax[i].Imaginary * ax[i].Imaginary + (ay == null ? 0 : ay[i].Real * ay[i].Real + ay[i].Imaginary * ay[i].Imaginary);
            for (int k = 0; k < Math.Min(4, live.Count); k++)
            {
                int i = live[k];
                edge += ax[i].Real * ax[i].Real + ax[i].Imaginary * ax[i].Imaginary + (ay == null ? 0 : ay[i].Real * ay[i].Real + ay[i].Imaginary * ay[i].Imaginary);
            }
            return tot > 0 && edge > 1e-10 * tot;
        }

        private static PulseField PropagateEnvelope(CompiledRun cr, PulseField p, NonlinearSegment seg, OmegaAxis axis, double arrival, double tauEl, string id, StepStatistics stats, Action<double> prog, out double lowFraction, out double inputNonPositive, ZSnapshotSink zs = null)
        {
            var g = p.Grid; int n = g.N;
            lowFraction = double.NaN; inputNonPositive = 0;
            Combine(seg.Background, axis, out var phX, out var ampX, out var phY, out var ampY);
            bool scalar = phY == null && p.Ay.All(c => c == Complex.Zero) && !seg.Medium.HasCubicAnisotropy;   // the orthogonal wave (XPW) needs the y component
            var prob = new EnvelopeProblem(g, seg.Medium, seg.Beam, seg.LengthM, phX, ampX, phY, ampY, scalar, arrival, tauEl, id);
            var state = new Complex[prob.Length];
            Array.Copy(p.Ax, 0, state, 0, n);
            if (!scalar) Array.Copy(p.Ay, 0, state, n, n);
            stats.Representation = scalar ? "envelope (x only)" : "envelope (x, y)";
            zs?.Attach(stats, s => { var sx = new Complex[n]; Array.Copy(s, 0, sx, 0, n); Complex[] sy = null; if (!scalar) { sy = new Complex[n]; Array.Copy(s, n, sy, 0, n); } return (sx, sy); });
            if (prob.NonPositiveBins != null)
            {
                double e2 = 0; foreach (int i in prob.NonPositiveBins) if (ampX[i] < 1e-12) e2 += p.Ax[i].Real * p.Ax[i].Real + p.Ax[i].Imaginary * p.Ax[i].Imaginary + p.Ay[i].Real * p.Ay[i].Real + p.Ay[i].Imaginary * p.Ay[i].Imaginary;
                double tot = 0; for (int i = 0; i < n; i++) tot += p.Ax[i].Real * p.Ax[i].Real + p.Ax[i].Imaginary * p.Ax[i].Imaginary + p.Ay[i].Real * p.Ay[i].Real + p.Ay[i].Imaginary * p.Ay[i].Imaginary;
                if (tot > 0 && e2 > 1e-12 * tot) inputNonPositive = e2 / tot * p.TotalEnergyJ();
            }
            // a response in lab time (t_lab) turns along the element at its own frequencies times n_g / c, whatever the field does, and the
            // error estimate does not see it: the steps are sized from its quadrature error (Physics/LabModulationStepCap.cs)
            var outS = Steppers.Propagate(prob, state, prob.WithLabModulationCap(cr.Run.Stepper, MismatchCapEvery), stats, prog);
            if (prob.LabCapLeastM < Math.Min(cr.Run.Stepper.MaxStepM, seg.LengthM))
                stats.Notes.Add(string.Format(CultureInfo.InvariantCulture, LabCapNote, prob.LabCapLeastM, prob.LabCapEntranceM));
            var ax = new Complex[n]; var ay = new Complex[n];
            Array.Copy(outS, 0, ax, 0, n);
            if (!scalar) Array.Copy(outS, n, ay, 0, n);
            // WP P11: the spectrum reached the lowest positive bins (the drive is projected onto omega > 0, nothing is dropped)
            if (ReachedZeroFrequency(g, ampX, ax, ay))
            {
                // WP P11: the share of the output below half the carrier frequency (the drive never reaches omega <= 0 now)
                double low = 0, all = 0;
                for (int i = 0; i < n; i++)
                {
                    double e2 = ax[i].Real * ax[i].Real + ax[i].Imaginary * ax[i].Imaginary + (scalar ? 0 : ay[i].Real * ay[i].Real + ay[i].Imaginary * ay[i].Imaginary);
                    all += e2; if (g.OmegaAbsolute[i] < 0.5 * g.CarrierOmega) low += e2;
                }
                lowFraction = all > 0 ? low / all : 0;
            }
            return p.WithSpectrum(ax, ay);
        }

        /// <summary>The Yudin-Ivanov sub-cycle shape reads the phase of the field from E^2 = 2 &lt;E^2&gt; cos^2 phi, which holds for a linearly
        /// polarised field of one colour only (at any azimuth). An elliptical or circular pulse (|S3| / S0 above 1 %) or a pulse with more than
        /// 1e-3 of its energy outside half to one and a half times the carrier (a second colour, a harmonic) is refused.</summary>
        internal static void CheckYudinIvanovField(NonlinearSegment seg, PulseField p, string id)
        {
            if (!seg.Medium.ExtraResponses.Any(r => r is PlasmaResponse pr && pr.Channels.Any(ch => ch.Rate is YudinIvanovRate))) return;
            var g = p.Grid; double w0 = g.ReportOmega, all = 0, off = 0, s3 = 0;
            for (int i = 0; i < g.N; i++)
            {
                double e = p.Ax[i].Real * p.Ax[i].Real + p.Ax[i].Imaginary * p.Ax[i].Imaginary + p.Ay[i].Real * p.Ay[i].Real + p.Ay[i].Imaginary * p.Ay[i].Imaginary;
                all += e;
                double w = g.OmegaAbsolute[i];
                if (w < 0.5 * w0 || w > 1.5 * w0) off += e;
                s3 += 2 * (Complex.Conjugate(p.Ax[i]) * p.Ay[i]).Imaginary;
            }
            if (!(all > 0)) return;
            if (Math.Abs(s3) > 0.01 * all)
                throw new Models.ModelException(string.Format(CultureInfo.InvariantCulture, "element '{0}': ionization.subCycle \"yudinIvanov\" reads the phase of a linearly polarised field, and this pulse is elliptical (|S3| / S0 = {1:G3}); use subCycle \"quasiStatic\" or a linearly polarised pulse.", id, Math.Abs(s3) / all));
            if (off > 1e-3 * all)
                throw new Models.ModelException(string.Format(CultureInfo.InvariantCulture, "element '{0}': ionization.subCycle \"yudinIvanov\" reads the phase of a field of one colour, and this pulse has {1:G3} of its energy outside half to one and a half times the carrier (a second colour or a harmonic); use subCycle \"quasiStatic\".", id, off / all));
        }

        /// <summary>The factor n0 / n(omega) on the nonlinear rate of the field bins below the element's THz split (0 elsewhere), or null.</summary>
        private static double[] LowFrequencyScale(NonlinearSegment seg, FrequencyGrid field, double n0)
        {
            if (!(seg.ThzSplitRad > 0)) return null;
            var idx = new List<int>(); var w = new List<double>();
            for (int j = field.N / 2 + 1; j < field.N; j++)
            {
                double om = field.OmegaAbsolute[j];
                if (om >= seg.ThzSplitRad) break;
                idx.Add(j); w.Add(om);
            }
            if (idx.Count == 0) return null;
            var nOm = new double[w.Count];
            seg.Material.Index.Evaluate(w.ToArray(), nOm);
            var scale = new double[field.N];
            for (int k = 0; k < idx.Count; k++) scale[idx[k]] = nOm[k] > 0 && !double.IsInfinity(nOm[k]) ? n0 / nOm[k] : 1;
            return scale;
        }

        /// <summary>A note when the record holds light below the lowest frequency of a catalogue THz index (the Lorentz form is extrapolated there).</summary>
        private static void NoteThzExtrapolation(ElementRecord rec, Material m, FrequencyGrid field, Complex[] state, bool vector, int jEnd)
        {
            if (!(MaterialLibrary.ThzData(m.Index) is LorentzOscillatorIndex thz)) return;
            int nf = field.N; double under = 0, all = 0;
            for (int c = 0; c < (vector ? 2 : 1); c++)
                for (int j = nf / 2 + 1; j < jEnd; j++)
                {
                    var v = state[c * nf + j]; double e2 = v.Real * v.Real + v.Imaginary * v.Imaginary;
                    all += e2;
                    if (field.OmegaAbsolute[j] < 2 * Math.PI * thz.ValidFromHz) under += e2;
                }
            if (under > 1e-6 * all)
                rec.Notes.Add(string.Format(CultureInfo.InvariantCulture, "{0} THz data were fitted from {1:G3} THz up; below, where the field has {2:G3} of its low-frequency energy, the Lorentz form is extrapolated", thz.Source.EntryId.Replace("-THz", ""), thz.ValidFromHz * 1e-12, under / all));
        }

        /// <summary>Stores the low-frequency part (bins [N/2, jEnd)) of the exit field on the element record: spectrum, time field, energy and peak field.</summary>
        /// <summary>The low-frequency record. <paramref name="low"/>: the drive factor n0 / n(omega) below the split (or null); the spectrum is
        /// converted to power in the medium with its inverse, the peak field (V/m) comes from the state itself, which is the real field
        /// referred to the carrier index <paramref name="n0"/>.</summary>
        private static void RecordLowFrequency(ElementRecord rec, NonlinearSegment seg, FrequencyGrid field, Complex[] state, bool vector, int jEnd, double energyJ, double[] low, double n0)
        {
            int nf = field.N, half = nf / 2, m = jEnd - half;
            if (m <= 0) return;
            rec.Values["lowFrequencyEnergyJ"] = energyJ;
            var freq = new double[m];
            for (int k = 0; k < m; k++) freq[k] = field.OmegaAbsolute[half + k] / (2 * Math.PI);
            rec.AddArray("lowFrequencyFrequencyHz", freq, "Hz", "frequency axis of the low-frequency output");
            int comps = vector ? 2 : 1;
            double peakSq = 0;   // the largest square of a real field component, referred to n0
            for (int c = 0; c < comps; c++)
            {
                string suffix = c == 0 ? "" : "Y";
                var spec = new double[2 * m];
                var full = new Complex[nf]; var raw = new Complex[nf];
                for (int k = 0; k < m; k++)
                {
                    var r0 = state[c * nf + half + k];
                    var v = low != null && low[half + k] > 0 ? r0 / Math.Sqrt(low[half + k]) : r0;   // power in the medium
                    spec[2 * k] = v.Real * field.DTime; spec[2 * k + 1] = v.Imaginary * field.DTime;
                    full[half + k] = v; raw[half + k] = r0;
                    if (k > 0) { full[half - k] = Complex.Conjugate(v); raw[half - k] = Complex.Conjugate(r0); }
                }
                rec.AddArray("lowFrequencySpectrum" + suffix, spec, "sqrt(W) s", "Fourier transform (re, im) of the low-frequency wave in sqrt(W) at the element's end, inside it: |S|^2 is power in the medium, the energy is the sum of |S|^2 df over the frequencies, counted twice except at 0", m, 2);
                var t = SpectralTransform.FreqToTime(full);
                var tr = SpectralTransform.FreqToTime(raw);
                for (int i = 0; i < nf; i++) peakSq = Math.Max(peakSq, tr[i].Real * tr[i].Real);
                // store the time field on a coarser axis that still resolves the highest recorded frequency
                double top = field.OmegaAbsolute[jEnd - 1];
                int step = Math.Max(1, (int)Math.Floor(Math.PI / (2 * Math.Max(top, field.DOmega) * field.DTime)));
                var time = new double[(nf + step - 1) / step]; var e = new double[time.Length];
                for (int k = 0; k < time.Length; k++) { time[k] = field.Time[k * step]; e[k] = t[k * step].Real; }
                if (c == 0) rec.AddArray("lowFrequencyTimeS", time, "s", "time axis of the low-frequency field (retarded frame of the group delay)");
                rec.AddArray("lowFrequencyField" + suffix, e, "sqrt(W)", "low-frequency wave in sqrt(W) (the transform of lowFrequencySpectrum); in a medium whose index changes over the band it is not proportional to the field: read the field in V/m from lowFrequencyPeakFieldVPerM");
            }
            double aeff = seg.Beam.EffectiveArea(seg.LengthM);
            if (peakSq > 0) rec.Values["lowFrequencyPeakFieldVPerM"] = Math.Sqrt(peakSq / (n0 * PhysicalConstants.SpeedOfLightMPerS * PlasmaResponse.RateConstants.Eps0FPerM * aeff));
        }

        /// <summary>A warning when a tilted-pulse-front element has light (above the split) within 5 % of the carrier of a half-way frequency
        /// (m + 1/2) w0, where its angular-dispersion term changes from one harmonic band to the next.</summary>
        private static void WarnNearHalfHarmonic(ElementRecord rec, NonlinearSegment seg, FrequencyGrid field, Complex[] state, bool vector, double w0)
        {
            if (!seg.TiltedPulseFront) return;
            int nf = field.N; double near = 0, all = 0, at = 0;
            for (int c = 0; c < (vector ? 2 : 1); c++)
                for (int j = nf / 2 + 1; j < nf; j++)
                {
                    double w = field.OmegaAbsolute[j];
                    if (w < seg.ThzSplitRad) continue;
                    var v = state[c * nf + j]; double e2 = v.Real * v.Real + v.Imaginary * v.Imaginary;
                    all += e2;
                    double x = w / w0 - Math.Floor(w / w0);
                    if (w > w0 && Math.Abs(x - 0.5) <= 0.05) { near += e2; at = Math.Floor(w / w0) + 0.5; }
                }
            if (near > 1e-6 * all)
                rec.TermWarnings.Add(string.Format(CultureInfo.InvariantCulture, "the tilted pulse front's angular dispersion changes from one harmonic band to the next at {0:G3} times the carrier, where the field has {1:G3} of its energy (within 5 %); the phase there is not continuous.", at, near / all));
        }

        /// <summary>A warning when the split index has light near its discontinuity.</summary>
        private static void WarnNearCrossover(ElementRecord rec, NonlinearSegment seg, FrequencyGrid field, Complex[] state, bool vector)
        {
            if (!(seg.Material.Index is SplitIndex s)) return;
            int nf = field.N; double near = 0, all = 0;
            for (int c = 0; c < (vector ? 2 : 1); c++)
                for (int j = nf / 2 + 1; j < nf; j++)
                {
                    var v = state[c * nf + j]; double e2 = v.Real * v.Real + v.Imaginary * v.Imaginary;
                    all += e2;
                    if (Math.Abs(field.OmegaAbsolute[j] - s.CrossoverRad) <= 0.1 * s.CrossoverRad) near += e2;
                }
            if (near > 1e-6 * all)
                rec.TermWarnings.Add(string.Format(CultureInfo.InvariantCulture, "the split index is discontinuous at {0:G4} THz, where the field has {1:G3} of its energy (within 10 %); move the crossover away from the light.", s.CrossoverHz * 1e-12, near / all));
        }

        /// <summary>Sum over the terms of phi(w0) - tau w0 (the constant that <see cref="PhaseTerm"/> removes together with the delay), in rad;
        /// terms whose carrier phase is unknown (data give only a delay) count as zero.</summary>
        internal static double CarrierSlipRad(IEnumerable<LinearTerm> terms, FrequencyGrid g)
        {
            double c = 0;
            foreach (var t in terms)
            {
                var d = Reported(t, g);
                if (d.PhaseUnknown) continue;
                double v = d.FramePhaseRad - d.FrameDelayS * g.CarrierOmega;
                if (!double.IsNaN(v) && !double.IsInfinity(v)) c += v;
            }
            return c;
        }

        /// <summary>Multiplies the positive-frequency bins of a field state (one or two components of nf bins) by exp(-i slip), the negative ones by its conjugate.</summary>
        private static void RemoveSlip(Complex[] state, int nf, double slipRad)
        {
            var back = Complex.FromPolarCoordinates(1, -slipRad);
            for (int k = 0; k < state.Length; k++)
            {
                int j = k % nf;
                if (j > nf / 2) state[k] *= back; else if (j < nf / 2) state[k] *= Complex.Conjugate(back);
            }
        }

        /// <summary>True when the grid was marked for a second harmonic band (and still reaches it) with its centre on the frequency lattice.</summary>
        private static bool HoldsSecondHarmonic(FrequencyGrid g) =>
            g.SecondBandFromRad > 0 && g.OmegaAbsolute[g.N - 1] > g.SecondBandFromRad && Math.Abs(g.OmegaCenter / g.DOmega - Math.Round(g.OmegaCenter / g.DOmega)) < 1e-6;

        /// <summary>Steps between two evaluations of the carrier-resolved mismatch cap along an element. Every step: the cap reads the
        /// state and the stepper's own rate N(a) (no operator evaluation, no transform), and a cap that lags the field lets the steps alias
        /// a band that has just grown (the 150 kW fibre of CarrierStepTests during fission: 1.1e-5 from its converged field with the cap
        /// of 3 steps before, 3.5e-6 with the current one, in the same number of steps). Internal and settable for the tests only
        /// (int.MaxValue: the entrance field alone).</summary>
        internal static int MismatchCapEvery = 1;

        /// <summary>The note of an element whose steps the lab-time responses limited ({0}: the least cap, {1}: the cap at the entrance, m).</summary>
        internal const string LabCapNote = "steps of at most {0:G3} m (at the entrance {1:G3} m): the response in lab time turns along the element at its frequencies times n_g / c, which the error estimate does not see, so the steps are sized from its quadrature error";

        private static PulseField PropagateField(CompiledRun cr, PulseField p, NonlinearSegment seg, double arrival, double tauEl, string id, StepStatistics stats, ElementRecord rec, Action<double> prog, ZSnapshotSink zs = null, ThzLedger thz = null, ThzAction thzAction = null)
        {
            var g = p.Grid; int n = g.N;
            double harmonic = cr.Run.Physics.FieldHarmonic;
            // chi(2): the drive is dealiased above 2/3 of the field band -> make room for the second harmonic
            if (seg.Medium.ExtraResponses.Any(r => r is Chi2Response)) harmonic = Math.Max(harmonic, 4.5);
            var map = new FieldGridMapping(g, harmonic);
            // WP P11: input light at omega <= 0 has no place in the real field; book what ToField leaves out instead of losing it silently
            double eIn = p.TotalEnergyJ(), dropped = map.DroppedFraction(p.Ax) * EnergyNormalization.ComputeEnergyJFromFreqDomain(p.Ax, new Complex[n], g)
                + map.DroppedFraction(p.Ay) * EnergyNormalization.ComputeEnergyJFromFreqDomain(p.Ay, new Complex[n], g);   // y (linear only, or vector in a cubic crystal) is blocked at omega <= 0 too
            if (map.DroppedBins > 0)
                rec.Notes.Add(string.Format(CultureInfo.InvariantCulture, "{0} envelope bins at non-positive absolute frequency have no place in the real field; they held {1:G3} of the input energy", map.DroppedBins, eIn > 0 ? dropped / eIn : 0));
            if (dropped > 1e-12 * eIn) AddLoss(rec, "spectrum at non-positive frequency", dropped);
            double w0 = g.OmegaCenter, wTop = w0 + g.N / 2 * g.DOmega;
            // WP fix-3 / P11: the third harmonic spans 3 x the input band, so test its lower edge, not only 3 w0
            double wLoIn = LowestLitOmega(p);
            if (3 * wLoIn < wTop)
                rec.Notes.Add(string.Format(CultureInfo.InvariantCulture, "the third harmonic ({0:G4} um and up{1}) reaches into the envelope band and is kept in the output: the temporal envelope then beats with it, so read the fundamental's phase through a spectral band{2}", 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / (3 * wLoIn) * 1e6,
                    3 * w0 < wTop ? "; its carrier is in band too" : "; its carrier is above the band",
                    seg.Medium.EnableSelfSteepening ? "" : "; with selfSteepening off the drive of every frequency uses omega0, so the third harmonic is a third of its physical value (turn selfSteepening on for harmonics)"));
            var pos = map.PositiveAxis();
            Combine(seg.Background, pos, out var phX, out var ampX, out var phYp, out var ampYp);
            // The frame removal of a linear term takes out phi(w0) and tau (w - w0): a constant phase as well as a delay. On an envelope that
            // constant is a global phase; on the real field it is not (mixing products of two waves would carry it once, the generated wave
            // not at all, a spurious mismatch of omega0 (n - n_g) L / c). Keep the carrier-envelope slip c = phi(w0) - tau w0 inside the
            // propagation and take it out of the result again.
            double slipRad = CarrierSlipRad(seg.Background, g);
            if (slipRad != 0)
            {
                for (int i = 0; i < phX.Length; i++) phX[i] += slipRad;
                if (phYp != null) for (int i = 0; i < phYp.Length; i++) phYp[i] += slipRad;
            }
            // WP X2: a cubic-anisotropic (m3m) Kerr medium runs both components (the XPW starts from zero y); everything else stays scalar (x)
            // a plasma with a y component in the pulse also runs the vector form (ionisation follows |E|^2 = e_x^2 + e_y^2, circular light included)
            bool vector = seg.Medium.HasCubicAnisotropy || (FieldProblem.UsesVectorForPlasma(seg.Medium) && (p.Ay.Any(c => c != Complex.Zero) || (thz != null && thz.Active && thz.HasY)));
            CheckYudinIvanovField(seg, p, id);
            var prob = new FieldProblem(map, seg.Medium, seg.Beam, seg.LengthM, phX, ampX, arrival, tauEl, id, phYp, ampYp, vector) { N0 = seg.Material.IndexAt(g.ReportOmega) };   // the index at the pulse carrier, where the responses are evaluated
            int nf = map.Field.N;
            prob.LowFrequencyScale = LowFrequencyScale(seg, map.Field, prob.N0);
            // The state is the real field referred to the carrier index: E(omega) = e(omega) / sqrt(n0 c eps0 A_eff) at every frequency,
            // so a bin's power in the medium is |e|^2 n(omega) / n0. Below the split (where the drive takes n0 / n(omega)) that factor is
            // applied to every energy and spectrum taken from the state; elsewhere it is 1 (the drive and the energy both take n0).
            var low = prob.LowFrequencyScale;
            double ToPower(int j) => low != null && low[j] > 0 ? 1.0 / low[j] : 1.0;
            var e0 = map.ToField(p.Ax);
            double split = seg.ThzSplitRad;
            // the first field bin that belongs to the envelope band (or to the light above the split)
            int jLo = Math.Max(nf / 2, map.FieldIndex(0));
            if (split > 0) while (jLo < nf && map.Field.OmegaAbsolute[jLo] < split) jLo++;
            var thzIn = thz?.Enter(thzAction, rec, map.Field, jLo, vector, low);
            if (thzIn != null)
            {
                for (int j = 0; j < nf; j++) e0[j] += thzIn.Value.X[j];
                if (split <= 0) rec.Notes.Add("carried THz: this element has no THz split, so its nonlinear drive takes the index at the carrier for the THz too (set thzSplitHz)");
            }
            if (vector)
            {
                var e0y = map.ToField(p.Ay);
                if (thzIn != null) for (int j = 0; j < nf; j++) e0y[j] += thzIn.Value.Y[j];
                e0 = e0.Concat(e0y).ToArray();
            }
            stats.Representation = "carrier-resolved field (" + nf + " points, x" + map.Oversample + (vector ? ", x and y" : "") + ")";
            rec.Values["fieldSamplesPerCycle"] = 2 * Math.PI / (g.ReportOmega * map.Field.DTime);   // WP fix-8a: read by the birth-phase warning
            if (vector) rec.Notes.Add(seg.Medium.HasCubicAnisotropy ? "vector (x, y) carrier-resolved propagation (cubic Kerr anisotropy: the orthogonal wave, XPW, needs the y component)" : "vector (x, y) carrier-resolved propagation (the plasma follows |E|^2 = Ex^2 + Ey^2 of the two components)");
            Complex[] NoSlip(double z, Complex[] s) { if (slipRad == 0) return s; var q = (Complex[])s.Clone(); RemoveSlip(q, nf, slipRad * z / seg.LengthM); return q; }   // the slip builds up linearly along the element
            if (vector) zs?.Attach(stats, (z, s) => { var q = NoSlip(z, s); return (map.ToEnvelope(q.Take(nf).ToArray()), map.ToEnvelope(q.Skip(nf).ToArray())); });
            else zs?.Attach(stats, (z, s) => (map.ToEnvelope(NoSlip(z, s)), null));
            var stepper = cr.Run.Stepper;
            // the step control measures its error against the whole field, so it does not see the weak THz wave: with a split, at least 100 steps
            if ((seg.ThzSplitRad > 0 || thzIn != null) && seg.LengthM > 0) stepper = stepper.WithMaxStep(seg.LengthM / 100);
            // the adaptive stages must sample the phase mismatch of the waves the field drives (Steppers.MismatchStepCap): every entry whose
            // unsampled drive could put more than the tolerance into a step, judged from the state and its rate N(a) (the stepper's own, so
            // that no response is evaluated twice), and re-evaluated along the element (StepperSettings.StateStepCap): a spectrum that
            // broadens inside the element widens the generated bands, and a cap from the entrance field alone let the steps alias their mismatch further along
            double capEntrance = double.NaN, capLeast = double.PositiveInfinity;
            if (!string.Equals(stepper.Method, "rk4ip", StringComparison.OrdinalIgnoreCase) && !string.Equals(stepper.Method, "fixed", StringComparison.OrdinalIgnoreCase) && seg.LengthM > 0)
            {
                int carrierEntry = map.FieldIndex(g.CarrierIndex);
                var linear = prob.LinearRate;
                double tol = stepper.Tolerance;
                var capper = new Steppers.MismatchCap(linear, j => map.Field.OmegaAbsolute[j % nf], carrierEntry);
                double Cap(Complex[] state, Complex[] rate, double z, double fraction)
                {
                    double norm = 0;
                    for (int j = 0; j < state.Length; j++) norm += state[j].Real * state[j].Real + state[j].Imaginary * state[j].Imaginary;
                    double c = capper.Cap(rate, Math.Sqrt(norm), tol * fraction);
                    // a response in lab time turns along the element at its own frequencies times n_g / c (Physics/LabModulationStepCap.cs)
                    if (prob.HasLabModulation) c = Math.Min(c, prob.LabModulationStepCap(state, z, tol * fraction));
                    if (fraction < 1)   // the caps the steps were given (not the acceptance tests)
                    {
                        if (double.IsNaN(capEntrance)) capEntrance = c;
                        capLeast = Math.Min(capLeast, c);
                    }
                    return c;
                }
                stepper = stepper.WithStateStepCap(Cap, MismatchCapEvery);
            }
            var eAll = Steppers.Propagate(prob, e0, stepper, stats, prog);
            if (capLeast < Math.Min(cr.Run.Stepper.MaxStepM, seg.LengthM))
                rec.Notes.Add(string.Format(CultureInfo.InvariantCulture, "carrier-resolved steps of at most {0:G3} m (at the entrance {1:G3} m): the adaptive stages must sample the phase mismatch of the generated waves (harmonics){2}, or the error estimate misses it", capLeast, capEntrance,
                    prob.HasLabModulation ? ", and the response in lab time turns along the element at its frequencies times n_g / c (steps sized from its quadrature error)" : ""));
            // the low-frequency (THz) field as it leaves, in the retarded frame of the group delay: a copy before the carrier slip is taken out
            // (the slip is a constant phase of the optical waves, not of a wave generated far below them)
            var eLow = (Complex[])eAll.Clone();
            if (slipRad != 0) RemoveSlip(eAll, nf, slipRad);
            var e1 = vector ? eAll.Take(nf).ToArray() : eAll;
            var e1y = vector ? eAll.Skip(nf).ToArray() : null;
            // energy that left the envelope band (harmonics)
            // the state carries the positive frequencies (the negative half is not propagated): energy = DC + 2 x positive half
            double fieldE = 0; int half = nf / 2;
            for (int j = half; j < nf; j++)
            {
                fieldE += (j == half ? 1 : 2) * ToPower(j) * (e1[j].Real * e1[j].Real + e1[j].Imaginary * e1[j].Imaginary);
                if (e1y != null) fieldE += (j == half ? 1 : 2) * ToPower(j) * (e1y[j].Real * e1y[j].Real + e1y[j].Imaginary * e1y[j].Imaginary);
            }
            fieldE = fieldE / map.Field.N * map.Field.DTime;
            var ax = map.ToEnvelope(e1);
            void ClearBelowSplit(Complex[] a) { if (split > 0) for (int i = 0; i < a.Length; i++) if (g.OmegaAbsolute[i] < split) a[i] = Complex.Zero; }
            ClearBelowSplit(ax);
            // y component: propagated with x (vector), else linear only
            Complex[] ay = p.Ay;
            if (vector) { ay = map.ToEnvelope(e1y); ClearBelowSplit(ay); }
            else if (p.Ay.Any(c => c != Complex.Zero))
            {
                var axisE = OmegaAxis.FromGrid(g);
                Combine(seg.Background, axisE, out var px, out var amx, out var py, out var amy);
                ay = new Complex[n];
                for (int i = 0; i < n; i++) ay[i] = p.Ay[i] * Complex.FromPolarCoordinates((amy ?? amx)[i], (py ?? px)[i]);
            }
            var q = p.WithSpectrum(ax, ay);
            double inBand = EnergyNormalization.ComputeEnergyJFromFreqDomain(ax, vector ? ay : new Complex[n], g);
            // WP P11: light below the band's lower edge (one-cycle broadening, difference frequencies) is not a harmonic: book it apart
            double below = 0;
            for (int j = half; j < Math.Min(jLo, e1.Length); j++)
            {
                below += (j == half ? 1 : 2) * ToPower(j) * (e1[j].Real * e1[j].Real + e1[j].Imaginary * e1[j].Imaginary);
                if (e1y != null) below += (j == half ? 1 : 2) * ToPower(j) * (e1y[j].Real * e1y[j].Real + e1y[j].Imaginary * e1y[j].Imaginary);
            }
            below = below / map.Field.N * map.Field.DTime;
            double outOfBand = fieldE - inBand - below;
            // carried on (physics.carryThz): the ledger books it instead of "low frequencies (out of band)"
            bool carried = thz != null && (split > 0 || thzIn != null);
            double thzInside = carried ? thz.Exit(thzAction, rec, seg, map.Field, eLow, vector, jLo, low) : 0;
            if (below > 1e-12 * fieldE)
            {
                if (!carried) AddLoss(rec, "low frequencies (out of band)", below);
                else if (below - thzInside > 1e-12 * fieldE) AddLoss(rec, "low frequencies (out of band)", below - thzInside);   // zero frequency is not carried
                rec.Notes.Add(string.Format(CultureInfo.InvariantCulture, split > 0 && carried ? "{0:G3} J below the low-frequency limit (under {1:G4} um) recorded as the low-frequency output and carried to the later elements" : split > 0 ? "{0:G3} J below the low-frequency limit (under {1:G4} um) recorded as the low-frequency output and not tracked further" : "{0:G3} J generated below the envelope band (under {1:G4} um) and not tracked further",
                    below, 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / map.Field.OmegaAbsolute[jLo] * 1e6));
            }
            // with a split the THz output is recorded even when it is too weak to matter in the energy budget
            if (split > 0 || below > 1e-12 * fieldE) RecordLowFrequency(rec, seg, map.Field, eLow, vector, jLo, below, low, prob.N0);
            if (split > 0) NoteThzExtrapolation(rec, seg.Material, map.Field, eLow, vector, jLo);
            if (split <= 0 && below <= 1e-12 * fieldE && seg.Medium.ExtraResponses.Any(r => r is PlasmaResponse) && map.Field.OmegaAbsolute[jLo] < 0.1 * w0 && cr.Run.Pulse.SecondColour != null)
                rec.Notes.Add("two-colour plasma: the envelope band reaches down to " + (map.Field.OmegaAbsolute[jLo] / (2 * Math.PI) * 1e-12).ToString("G3", CultureInfo.InvariantCulture) + " THz, so no low-frequency (THz) output is recorded; set physics.thzSplitHz (or thzSplitHz on the element) to record it");
            if (rec.Values.ContainsKey("lowFrequencyEnergyJ") && seg.Medium.ExtraResponses.Any(r => r is PlasmaResponse pr && !pr.FrequencyResolved))
                rec.Notes.Add("plasma THz needs ionization.frequencyResolved true: the carrier-value Drude term is not the plasma current, so the low-frequency output is wrong");
            WarnNearCrossover(rec, seg, map.Field, eAll, vector);
            WarnNearHalfHarmonic(rec, seg, map.Field, eAll, vector, g.ReportOmega);
            if (outOfBand > 1e-12 * fieldE) { AddLoss(rec, "harmonics (out of band)", outOfBand); rec.Notes.Add(string.Format(CultureInfo.InvariantCulture, "{0:G3} J generated above the envelope band (harmonics) and not tracked further", outOfBand)); }
            return q;
        }

        /// <summary>The lowest absolute frequency (&gt; 0) at which the pulse's spectrum is above 1e-6 of its peak.</summary>
        internal static double LowestLitOmega(PulseField p)
        {
            var s = p.SpectralIntensity(); double mx = s.Max(), lo = p.Grid.OmegaCenter;
            for (int i = 0; i < s.Length; i++) { double w = p.Grid.OmegaAbsolute[i]; if (w > 0 && s[i] > 1e-6 * mx && w < lo) lo = w; }
            return lo;
        }

        public static double OutsideFraction(PulseField p, double lo, double hi)
        {
            var s = p.SpectralIntensity(); double tot = 0, o = 0;
            for (int i = 0; i < s.Length; i++) { tot += s[i]; double w = p.Grid.OmegaAbsolute[i]; if (w < lo || w > hi) o += s[i]; }
            return tot > 0 ? o / tot : 0;
        }

        internal static ProbeSnapshot Snapshot(string id, PulseField p, int maxPoints)
        {
            var g = p.Grid;
            var pt = PulseMetrics.BeamPower(p);
            var sp = p.SpectralIntensity();
            var (tl, th) = PulseMetrics.SupportRange(pt, 1e-6);
            var (sl, sh) = PulseMetrics.SupportRange(sp, 1e-6);
            var s = new ProbeSnapshot { Id = id };
            s.TimeS = Crop(g.Time, tl, th, maxPoints); s.PowerW = CropMax(pt, tl, th, maxPoints);
            s.OmegaRadPerS = Crop(g.OmegaAbsolute, sl, sh, maxPoints); s.SpectrumPerOmega = CropMax(sp, sl, sh, maxPoints);
            s.WavelengthM = s.OmegaRadPerS.Select(w => 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / w).ToArray();
            var ph = p.SpectralPhaseUnwrappedX();
            s.PhaseRad = Crop(ph, sl, sh, maxPoints);
            return s;
        }

        /// <summary>Take [lo, hi], then decimate to at most max points by uniform picking.</summary>
        internal static double[] Crop(double[] a, int lo, int hi, int max)
        {
            int len = hi - lo + 1;
            if (max <= 0 || len <= max) { var r = new double[len]; Array.Copy(a, lo, r, 0, len); return r; }
            var o = new double[max];
            for (int i = 0; i < max; i++) o[i] = a[lo + (int)((long)i * (len - 1) / (max - 1))];
            return o;
        }

        /// <summary>As <see cref="Crop"/> but each output point is the max over its bin (keeps narrow peaks visible).</summary>
        internal static double[] CropMax(double[] a, int lo, int hi, int max)
        {
            int len = hi - lo + 1;
            if (max <= 0 || len <= max) { var r = new double[len]; Array.Copy(a, lo, r, 0, len); return r; }
            var o = new double[max];
            for (int i = 0; i < max; i++)
            {
                int a0 = lo + (int)((long)i * (len - 1) / (max - 1)), a1 = lo + (int)((long)(i + 1) * (len - 1) / (max - 1));
                double m = a[a0]; for (int k = a0; k <= Math.Min(a1, hi); k++) m = Math.Max(m, a[k]);
                o[i] = m;
            }
            return o;
        }
    }
}
