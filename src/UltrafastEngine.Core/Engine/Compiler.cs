using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using UltrafastEngine.Materials;
using UltrafastEngine.Models;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Pulses;
using UltrafastEngine.Specs;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;

namespace UltrafastEngine.Engine
{
    /// <summary>A nonlinear stretch of an element: medium, beam, and the element's linear operator over its full length.</summary>
    public sealed class NonlinearSegment
    {
        public NonlinearMedium Medium { get; set; }
        public IBeamModel Beam { get; set; }
        public double LengthM { get; set; }
        public Material Material { get; set; }
        public List<LinearTerm> Background { get; } = new List<LinearTerm>();
        public bool CarrierResolved { get; set; }
        /// <summary>THz split (rad/s) of carrier-resolved propagation: the low-frequency record lies below it and the nonlinear drive there uses
        /// the index at that frequency (docs/reference/thz.md); 0: off.</summary>
        public double ThzSplitRad { get; set; }
        /// <summary>The element has a tilted pulse front (pulseFrontTiltDeg &gt; 0): carrier-resolved propagation only.</summary>
        public bool TiltedPulseFront { get; set; }
        /// <summary>Kerr lens of the 1-D beam: null (off), "peak" or "pulseWeighted" (<see cref="KerrLens"/>); <see cref="KerrLensModel"/> is "secondMoment" or "paraxial".</summary>
        public string KerrLens { get; set; }
        public string KerrLensModel { get; set; } = "secondMoment";
        /// <summary>True when <see cref="Beam"/> is the tracked Gaussian beam (the element has no beam of its own); <see cref="TrackedIndex"/> is the
        /// index it was made for. The executor then replaces it by the Kerr-lensed beam carried from an earlier kerrLens element (Engine/CarriedBeam.cs).</summary>
        public bool BeamFromTracking { get; set; }
        public double TrackedIndex { get; set; } = 1.0;
        private NonlinearSegment Copy(NonlinearMedium medium, IBeamModel beam, IEnumerable<LinearTerm> background)
        {
            var s = new NonlinearSegment { Medium = medium, Beam = beam, LengthM = LengthM, Material = Material, CarrierResolved = CarrierResolved, KerrLens = KerrLens, KerrLensModel = KerrLensModel, BeamFromTracking = BeamFromTracking, TrackedIndex = TrackedIndex, ThzSplitRad = ThzSplitRad, TiltedPulseFront = TiltedPulseFront };
            s.Background.AddRange(background);
            return s;
        }
        /// <summary>The same segment with another beam (the executor replaces the beam by the self-focused one).</summary>
        public NonlinearSegment WithBeam(IBeamModel beam) => Copy(Medium, beam, Background);
        /// <summary>The same segment with another nonlinear medium (the executor drops a negligible plasma term).</summary>
        public NonlinearSegment WithMedium(NonlinearMedium medium) => Copy(medium, Beam, Background);
        /// <summary>The same segment with another background (the executor takes narrow lines out of the solver).</summary>
        public NonlinearSegment WithBackground(IEnumerable<LinearTerm> background) => Copy(Medium, Beam, background);
    }

    /// <summary>Surface data used for fluence / damage diagnostics.</summary>
    public sealed class SurfaceInfo
    {
        public double BeamRadiusXM { get; set; } = double.NaN;
        public double BeamRadiusYM { get; set; } = double.NaN;
        public LidtSpec Lidt { get; set; }
        public double AoiRad { get; set; }
        public string Coating { get; set; }
    }

    /// <summary>An element after compilation: its linear terms (before and after any nonlinear segment) and the
    /// nonlinear segment itself.</summary>
    public sealed class CompiledElement
    {
        public SystemElement Source { get; set; }
        public string Id { get; set; }
        public string Type { get; set; }
        public string Label { get; set; }
        public bool Enabled { get; set; } = true;
        public double LengthM { get; set; }
        public List<LinearTerm> Pre { get; } = new List<LinearTerm>();
        public NonlinearSegment Nonlinear { get; set; }
        public List<LinearTerm> Post { get; } = new List<LinearTerm>();
        /// <summary>The element an index or attenuation override is evaluated for (time, pass, element; docs/reference/models.md#time-in-the-index),
        /// or null. The executor sets its pass and reference lab time before each run of the element.</summary>
        public Models.ModifierContext IndexContext { get; set; }
        /// <summary>Optional: called with the pulse entering the element just before it is executed (run-time
        /// adjustments such as a gain scaled to a target output, and reports that need the actual pulse).</summary>
        public Action<Pulses.PulseField, ElementRecord> Prepare { get; set; }
        public SurfaceInfo Surface { get; set; }
        /// <summary>The material of a bulk-kind element, after overrides and the environment (null for other elements).</summary>
        public Material ThzMaterial { get; set; }
        /// <summary>What the element does to a carried THz field (physics.carryThz; Engine/ThzLedger.cs), or null.</summary>
        public ThzAction Thz { get; set; }
        /// <summary>Elements that are more than linear terms + a nonlinear segment (spatial, crystal, user, lens...).</summary>
        public IActiveElement Active { get; set; }
        public bool Probe { get; set; }
        public List<string> Notes { get; } = new List<string>();
        /// <summary>Tracked Gaussian beam at the entrance and exit (null when beam tracking is off).</summary>
        /// <summary>Virtual beams on this element's input ports, by port.</summary>
        public Dictionary<string, VirtualInput> VirtualInputs { get; } = new Dictionary<string, VirtualInput>(StringComparer.OrdinalIgnoreCase);
        public Optics.BeamState BeamIn { get; set; }
        public Optics.BeamState BeamOut { get; set; }
        /// <summary>The tracked beam just behind the front face (inside the element), set for an element whose front face is tilted or curved;
        /// null otherwise (the beam inside is then the entrance beam). The element's own beam models (bulk, spatial bulk) start from it.</summary>
        public Optics.BeamState BeamInside { get; set; }
        /// <summary>The tracked beam at the back vertex, inside the element just before its back face, set (with <see cref="BeamInside"/>) for an
        /// element whose faces are tilted or curved; null otherwise. The back face's nonlinear coating and the ghost overlap of curved faces use it.</summary>
        public Optics.BeamState BeamAtBackVertex { get; set; }
        /// <summary>Compile steps that need the tracked beam inside the element (they run after beam tracking, also when tracking is off): the
        /// back face's coating area, the ghost overlap of curved faces.</summary>
        internal List<Action> AfterTracking { get; } = new List<Action>();
        /// <summary>Largest delay (s, either sign) of satellite pulses the element creates (ghost replicas): the grid
        /// planner makes room for them.</summary>
        public double SatelliteDelayS { get; set; }
        /// <summary>The satellites the element creates, one entry per order: delay (s) and intensity relative to the main
        /// pulse. The grid planner makes room for every combination of satellites (across all elements) whose product
        /// level is above grid.satelliteLevel. An element that sets only <see cref="SatelliteDelayS"/> counts as one
        /// satellite of level 1 (always given room).</summary>
        public List<(double DelayS, double Level)> Satellites { get; } = new List<(double, double)>();
        /// <summary>Magnitude (s^2) of a spectral phase the element programs without declaring a group delay (an AOPDF or pulse shaper
        /// keeps GroupDelayAt = 0 so the arrival-time bookkeeping is unchanged). The grid planner stretches the pulse by
        /// GDD x bandwidth for it; contributions of several elements are added (worst case).</summary>
        public double ProgrammedGddS2 { get; set; }
        /// <summary>Refractive index the beam sees inside the element (for Gaussian beam tracking); NaN = unknown (free space).</summary>
        public double TrackingIndex { get; set; } = double.NaN;
        /// <summary>Thin lenses inside the element for Gaussian beam tracking: position from the entrance (m) and power
        /// 1/f (1/m, vacuum-equivalent, from the optical path difference), e.g. the slices of a thermal lens. The tracker
        /// crosses the element at <see cref="TrackingIndex"/> and applies each lens at its position.</summary>
        public List<(double ZM, double InvFocalM)> TrackLenses { get; set; }
        /// <summary>Distributed lenses inside the element for Gaussian beam tracking: start from the entrance (m), length (m) and the
        /// thin-lens-equivalent power 1/f (1/m) of each segment, e.g. the slices of a thermal lens. The tracker crosses each as a
        /// graded-index duct n(r) = n0 (1 - g² r² / 2) with g² = (1/f) / (n0 L) (<see cref="Optics.BeamState.Duct"/>).</summary>
        public List<(double ZM, double LengthM, double InvFocalM)> TrackDucts { get; set; }
        /// <summary>Passes through <see cref="TrackLenses"/> (a multipass amplifier) and the free path between them.</summary>
        public int TrackPasses { get; set; } = 1;
        public double TrackPassGapM { get; set; }
        /// <summary>The material inside the element (the index its end faces see from inside), set by the element's compiler; null
        /// when the element has no material of its own (Engine/CompilerCoatedFace.cs).</summary>
        public Material InsideMaterial { get; set; }
        /// <summary>The element's end faces ("faces", or a plate's coatings); null when it has none (Engine/CompilerCoatedFace.cs).</summary>
        public Optics.FaceSet Faces { get; set; }
        /// <summary>The faces read early by an element that needs the radii before AddFaceTerms (a thick lens); AddFaceTerms uses it instead of reading again.</summary>
        public Optics.FaceSet FacesRead { get; set; }
        /// <summary>Values the element reports in its record (summary.json), for example a thick lens's cardinal points.</summary>
        public Dictionary<string, double> ReportedValues { get; } = new Dictionary<string, double>();
        /// <summary>Nonlinear coating segments of the element's surfaces (a mirror's or an interface's <c>coating.nonlinear</c>): each runs before
        /// its anchor term in Pre (CoatingFaceSegment.cs); empty for every other element.</summary>
        public List<FaceSegmentSlot> FaceSegments { get; } = new List<FaceSegmentSlot>();
        /// <summary>Nonlinear face coatings an active element runs itself (an amplifier's faces, crossed on every pass), with the number of crossings of
        /// each (0 when it is found at run time); the grid planner's B estimate only.</summary>
        public List<(CoatingFaceSegment Segment, int Crossings)> PassSegments { get; } = new List<(CoatingFaceSegment, int)>();
        /// <summary>Group delay (s, of omega) of parts of an active element the linear terms do not show, for the grid planner (an
        /// amplifier's faces, crossed on every pass); null when none.</summary>
        public Func<double, double> ActiveGroupDelay { get; set; }

        public IEnumerable<LinearTerm> AllLinear => Pre.Concat(Nonlinear?.Background ?? Enumerable.Empty<LinearTerm>()).Concat(Post);

        public double GroupDelayAt(double w) => AllLinear.Sum(t => { double g = t.GroupDelayAt(w); return double.IsNaN(g) ? 0 : g; });
    }

    /// <summary>Everything needed to execute a run: grid, input pulse, compiled elements, provenance.</summary>
    public sealed class CompiledRun
    {
        public SystemDescription System { get; set; }
        public RunSpec Run { get; set; }
        /// <summary>The input beam of the run (its override, else the system's), a "cellMode" one solved into its Gaussian; null without one.</summary>
        public JsonObject InputBeam { get; internal set; }
        internal Lazy<double> InputPeakPower;
        /// <summary>Peak power of the input pulse (W), the default power of a "cellMode" beam.</summary>
        public double InputPeakPowerW => InputPeakPower.Value;
        public ModelRegistry Registry { get; set; }
        public FrequencyGrid Grid { get; set; }
        public PulseField Input { get; set; }
        public List<CompiledElement> Elements { get; } = new List<CompiledElement>();
        public ProvenanceLog Provenance { get; } = new ProvenanceLog();
        public List<string> Notes { get; } = new List<string>();
        public List<string> Warnings { get; } = new List<string>();
        public Dictionary<string, Material> Materials { get; } = new Dictionary<string, Material>(StringComparer.OrdinalIgnoreCase);
        public GridPlanner.GridPlan GridPlan { get; set; }
        /// <summary>The planner's estimate of the total B-integral (rad), NaN if the system has no nonlinear element planned for.</summary>
        internal double BIntegralEstimateRad { get; set; } = double.NaN;
        public double RequestedOmega0 { get; set; }
        /// <summary>Tracked Gaussian beam at the system input (null when beam tracking is off).</summary>
        public Optics.BeamState BeamAtInput { get; set; }
        /// <summary>The connected form of the system.</summary>
        public SystemGraph Graph { get; set; }
        /// <summary>Branched systems in a study: element outputs shared between points.</summary>
        public GraphCache GraphCache { get; set; }
        /// <summary>The memory the run is estimated to hold (also in <see cref="Notes"/>; docs/reference/memory.md).</summary>
        public MemoryEstimate Memory { get; set; }
    }

    /// <summary>
    /// Turns a system description + run spec into a <see cref="CompiledRun"/>: resolves materials and
    /// overrides (recording provenance), builds every element's linear terms and nonlinear segment, sizes the
    /// grid, and builds the input pulse.
    /// </summary>
    public static partial class Compiler
    {
        public static readonly string[] ElementTypes =
            { "beamSplitter", "polarizingSplitter", "leakMirror", "dichroic", "delay", "dispersion", "bulk", "gap", "fiber", "interface", "mirror", "grating", "gratingPair", "chirpedMirror", "aperture", "filter", "waveplate", "polarizer", "rotator", "probe", "custom", "lens", "user", "crystal", "gain", "amplifier", "saturableAbsorber", "sesam", "oscillator",
              "plate", "ndFilter", "thinFilmPolarizer", "faradayRotator", "wavefront", "mask", "modulator", "prism", "resonator", "bidirectional" };

        private sealed class Ctx
        {
            public SystemDescription Sys; public RunSpec Run; public ModelRegistry Reg; public OverrideSet Ov; public CompiledRun Out;
            public HashSet<OverrideRule> Used = new HashSet<OverrideRule>();
            /// <summary>Modifier rules (add / transform) already reported with "User override active" (one warning per rule).</summary>
            public HashSet<OverrideRule> ModifierWarned = new HashSet<OverrideRule>();
            /// <summary>Elements compiled so far per pass key (material name): the pass of a Sequential element at compile time.</summary>
            public Dictionary<string, int> PassCount = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            public BasisTracker Basis = new BasisTracker();
            public Material EnvAir;
            public bool AirReferenced;
            public bool EnvAirInGaps;
            /// <summary>The environment's gas state keys and regions (null: only environment.air applies, as before) and the z extent of every element.</summary>
            public EnvironmentSetting EnvSet;
            public Dictionary<string, (double Z0, double Z1)> ElementZ;
            public readonly HashSet<string> EnvNoted = new HashSet<string>();
            public double Omega0;
            public readonly Dictionary<string, double> PortOmega = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            public readonly Dictionary<string, double> PortTiltX = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            public double TiltX;
            public Optics.BeamState Track;
            /// <summary>Track spatio-temporal couplings with the beam / apply their group-delay dispersion to the pulse.</summary>
            public bool StcTrack, StcPhase, StcProfile;
        }

        /// <summary>The splitter family: one element with the coefficients and port names of each type.</summary>
        private static void CompileSplitter(Ctx c, SystemElement e, CompiledElement ce, string type)
        {
            var src = e;   // a "sameAs" copy was expanded from its source when the file was read (SameAsResolver)
            double Key(string name, double def) => Num(c, src, name, def);
            Func<double, (double Rx, double Ry)> reflect;
            Func<double, double, double> phaseR = null, phaseT = null;   // (omega, reference omega): GDD about the beam's own carrier
            string a = "a", b = "b", cPort = "c", dPort = "d", keep = "c";
            // a coating stack (Engine/CompilerSplitterCoating.cs) replaces the parametric splitting ratio; without one the splitter is as before
            var stackCoefficients = ReadSplitterCoating(c, e, ce, type);
            if (stackCoefficients != null) { reflect = null; if (type == "leakmirror") { a = "in"; b = "back"; cPort = "leak"; dPort = "out"; keep = "out"; } }
            else switch (type)
            {
                case "beamsplitter":
                {
                    double R = Key("reflectivity", 0.5);
                    if (R < 0 || R > 1) throw new JsonException("reflectivity must be between 0 and 1");
                    reflect = w => (R, R);
                    break;
                }
                case "polarizingsplitter":
                {
                    double tp = Key("transmissionP", 1), rs = Key("reflectivityS", 1);
                    if (tp < 0 || tp > 1 || rs < 0 || rs > 1) throw new JsonException("transmissionP and reflectivityS must be between 0 and 1");
                    reflect = w => (1 - tp, rs);
                    break;
                }
                case "leakmirror":
                {
                    a = "in"; b = "back"; cPort = "leak"; dPort = "out"; keep = "out";
                    double T = Key("transmission", 0.01);
                    var wl = src.Json.GetDoubleArray("wavelengthsM"); var ts = src.Json.GetDoubleArray("transmissionSpectrum");
                    if (ts != null && (wl == null || wl.Length != ts.Length)) throw new JsonException("transmissionSpectrum needs wavelengthsM of the same length");
                    var order = wl == null ? null : Enumerable.Range(0, wl.Length).OrderBy(i => wl[i]).ToArray();
                    double TAt(double w)
                    {
                        if (ts == null) return T;
                        double l = 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / w;
                        if (l <= wl[order[0]]) return ts[order[0]];
                        for (int i = 1; i < order.Length; i++)
                            if (l <= wl[order[i]]) { double f = (l - wl[order[i - 1]]) / (wl[order[i]] - wl[order[i - 1]]); return ts[order[i - 1]] + f * (ts[order[i]] - ts[order[i - 1]]); }
                        return ts[order[order.Length - 1]];
                    }
                    reflect = w => { double r = 1 - TAt(w); return (r, r); };
                    double gddR = Key("gddFs2", 0) * 1e-30, gddT = Key("leakGddFs2", 0) * 1e-30;
                    if (gddR != 0) phaseR = (w, wr) => 0.5 * gddR * (w - wr) * (w - wr);
                    if (gddT != 0) phaseT = (w, wr) => 0.5 * gddT * (w - wr) * (w - wr);
                    break;
                }
                default: // dichroic
                {
                    double edge = Key("edgeWavelengthM", double.NaN), width = Key("edgeWidthM", 10e-9);
                    if (double.IsNaN(edge)) throw new JsonException("a dichroic needs edgeWavelengthM");
                    bool longR = src.Json.GetBool("reflectLong", true);
                    reflect = w =>
                    {
                        // logistic edge: 10-90 % in ln(81) widths of the scale
                        double l = 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / w, u = (l - edge) / (width / Math.Log(81));
                        double r = 1 / (1 + Math.Exp(longR ? -u : u));
                        return (r, r);
                    };
                    break;
                }
            }
            string port = e.Json.GetString("output", keep);
            port = port == "transmitted" ? cPort : port == "reflected" ? dPort : port;
            if (port != cPort && port != dPort) throw new JsonException("output must be " + cPort + " or " + dPort);
            ReadVirtualInputs(c, e, ce);
            VirtualInput onB = null;
            if (!c.Out.Graph.IsBranched && ce.VirtualInputs.TryGetValue(b, out onB) && onB.CoherentWith == null)
                throw new JsonException("in a Sequential system the virtual beam on port " + b + " must give coherentWith: \"input\" (only one pulse continues, so an incoherent sum cannot be held)");
            double side = e.Json.GetInt("side", 1) == 2 ? -1 : 1;
            var bs = stackCoefficients != null
                ? new BeamSplitterElement(e.Type, stackCoefficients, side, a, b, cPort, dPort, port, c.Out.Graph.IsBranched ? null : onB)
                : new BeamSplitterElement(e.Type, reflect, phaseR, phaseT, side, a, b, cPort, dPort, port, c.Out.Graph.IsBranched ? null : onB);
            if (type == "beamsplitter" || type == "polarizingsplitter") AddSplitterGlass(c, src, ce, bs);
            ce.Active = bs;
        }

        /// <summary>The glass of a plate or cube splitter: <c>material</c> over <c>transmittedThicknessM</c> on the transmitted paths
        /// (a -> c, b -> d) and <c>reflectedThicknessM</c> on the reflected ones (a -> d, b -> c). Each path gets the terms a plate's
        /// bulk would (dispersion, and the material's absorption), applied after the split; no glass key: nothing is added.</summary>
        private static void AddSplitterGlass(Ctx c, SystemElement e, CompiledElement ce, BeamSplitterElement bs)
        {
            double lt = Num(c, e, "transmittedThicknessM", 0), lr = Num(c, e, "reflectedThicknessM", 0);
            if (double.IsNaN(lt) || lt < 0) throw new JsonException("transmittedThicknessM must be a non-negative glass path length (m)");
            if (double.IsNaN(lr) || lr < 0) throw new JsonException("reflectedThicknessM must be a non-negative glass path length (m)");
            string name = Str(c, e, "material", null);
            if (string.IsNullOrEmpty(name))
            {
                if (lt > 0 || lr > 0) throw new JsonException("transmittedThicknessM / reflectedThicknessM need a \"material\" (the splitter's glass)");
                return;
            }
            if (lt == 0 && lr == 0) { ce.Notes.Add(e.Type + ": a material without transmittedThicknessM or reflectedThicknessM adds no dispersion; give the glass path length of each port"); return; }
            var m = GetMaterial(c, name);
            void Fill(List<LinearTerm> terms, double l)
            {
                if (l <= 0) return;
                terms.Add(new BulkTerm(m, l));
                if (m.Attenuation != null) terms.Add(new AttenuationTerm(m.Attenuation, l, m.Name));
            }
            Fill(bs.TransmittedGlass, lt); Fill(bs.ReflectedGlass, lr);
            c.Out.Provenance.Record("element:" + e.Id, "glass", string.Format(CultureInfo.InvariantCulture, "material {0} ({1}): {2:G6} m transmitted, {3:G6} m reflected", m.Name, m.Index.Description, lt, lr),
                e.Json.Has("material") ? ModelSource.SystemData : ModelSource.SystemOverride, "system file");
            if (m.Used.TryGetValue("index", out var indexQ)) c.Out.Provenance.UseCatalogue("element:" + e.Id, "index", indexQ, m.Name, c.Out.Notes);
        }

        /// <summary>Read an element's "inputs": virtual beams by port.</summary>
        private static void ReadVirtualInputs(Ctx c, SystemElement e, CompiledElement ce)
        {
            var inputs = e.Json.GetObject("inputs");
            if (inputs == null) return;
            var ports = Ports.Inputs(e);
            foreach (var kv in inputs)
            {
                var o = kv.Value.AsObject();
                if (o.GetBool("virtual", false)) continue;
                string port = int.TryParse(kv.Key, out int n) && n >= 1 && n <= ports.Length ? ports[n - 1] : kv.Key;
                var aux = AuxBeamSpec.FromJson(o, c.Sys.BaseDirectory, "element " + e.Id + ".inputs." + kv.Key);
                aux.Role = port;
                ce.VirtualInputs[port] = new VirtualInput { Spec = aux, PhaseRad = o.GetDouble("phaseRad", 0), CoherentWith = o.GetString("coherentWith") };
            }
        }

        public static CompiledRun Compile(SystemDescription sys, RunSpec run, ModelRegistry registry = null)
        {
            Plugins.PluginManager.EnsureLoaded();
            registry = registry ?? ModelRegistry.CreateDefault();
            // signals (docs/reference/models.md#signals): the run spec's replace the system file's by name; a registry fork resolves them
            var signalNotes = new List<string>();
            var signals = SignalSet.Build(sys.Signals, run.Signals, registry, signalNotes);
            if (signals.Count > 0) registry = registry.WithSignals(signals);
            var c = new Ctx { Sys = sys, Run = run, Reg = registry, Ov = new OverrideSet(), Out = new CompiledRun { System = sys, Run = run, Registry = registry } };
            c.Out.Notes.AddRange(signalNotes);
            c.Ov.AddRange(sys.Overrides);
            c.Ov.AddRange(run.Overrides);
            foreach (var r in c.Ov.Rules) r.CheckMode();   // a mode the property does not take (transform on timeResponse, add on n2) is an error
            foreach (var r in c.Ov.Rules) LayerPerturbation.CheckRule(r);   // layer rules: target, property, no time (Physics/LayerOverrides.cs)
            c.Out.Notes.AddRange(sys.MigrationNotes);
            c.Out.Notes.AddRange(run.MigrationNotes);
            // unknown keys (typos, options of another element type) against the option registry
            var optionWarnings = Schema.Validator.CheckSystem(sys).Concat(Schema.Validator.CheckRun(run)).ToList();
            // ULTRAFAST_STRICT_OPTIONS=1 turns them into errors (CI, development)
            if (optionWarnings.Count > 0 && Environment.GetEnvironmentVariable("ULTRAFAST_STRICT_OPTIONS") == "1") throw new JsonException(string.Join("\n", optionWarnings));
            c.Out.Warnings.AddRange(optionWarnings);

            var env = sys.Environment ?? new JsonObject();
            c.AirReferenced = string.Equals(env.GetString("indexReference", sys.Source.GetString("kind") == "zemax" ? "air" : "vacuum"), "air", StringComparison.OrdinalIgnoreCase);
            var airSpec = env.GetObject("air");
            c.EnvAir = new Material
            {
                Name = "Air(environment)",
                Index = airSpec != null ? AirIndexFrom(c, airSpec, "environment.air") : new CiddorAirIndex(),
                IsGas = true
            };
            // opt-in: the environment's air (humidity, temperature, pressure, gas lines) is the "Air" of every gap
            c.EnvAirInGaps = airSpec != null && airSpec.GetBool("applyToGaps", false);
            c.EnvSet = EnvironmentSetting.FromJson(env);
            if (c.EnvSet != null)
            {
                if (c.EnvSet.HasBaseState && c.EnvAirInGaps) throw new JsonException("environment gives both gas / pressurePa / temperatureK / relativeHumidity / dewPointK / co2Ppm and environment.air with \"applyToGaps\": the two would describe the same air twice. Remove \"applyToGaps\" (the state keys already apply to every gap) or move the state into environment.air.");
                c.ElementZ = new Dictionary<string, (double, double)>(StringComparer.OrdinalIgnoreCase);
                double zAcc = 0;
                foreach (var el in sys.Elements) { double len = el.Json.GetDouble("lengthM", 0); if (double.IsNaN(len) || len < 0) len = 0; c.ElementZ[el.Id] = (zAcc, zAcc + len); zAcc += len; }
                if (c.EnvSet.HasBaseState && airSpec == null)
                {
                    var baseState = c.EnvSet.StateFor("", 0, 0, null, null, new List<string>(), out _);
                    if (baseState != null && baseState.IsAir) c.EnvAir.Index = AirIndexFor(c, baseState);
                }
            }
            if (c.EnvAirInGaps) c.Out.Notes.Add("environment.air is applied to every air gap: " + c.EnvAir.Index.Description + (c.EnvAir.Index is IAttenuation ? " (with absorption)" : "") + "; a gap's own \"air\" overrides it.");

            double lambda0 = run.Pulse.ResolveCenterWavelengthM();
            c.Omega0 = 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / lambda0;
            c.Out.RequestedOmega0 = c.Omega0;

            // ---- Gaussian beam tracking (q parameters through the system)
            string btMode = (run.Physics.BeamTracking ?? "auto").ToLowerInvariant();
            var ibj = run.InputBeam ?? sys.InputBeam;
            double omegaRun = c.Omega0;
            var compiled = c.Out;
            c.Out.InputPeakPower = new Lazy<double>(() =>
            {
                // asked for only by a "cellMode" beam without "peakPowerW"
                compiled.Notes.Add("cellMode beam: peak power of the input pulse; give peakPowerW for the power in the cell.");
                return PeakOfInput(run.Pulse, run.Grid, omegaRun);
            });
            if (Lasers.CellModeBeam.Is(ibj))
                ibj = BeamSpec(c, ModelSpec.FromJson(ibj, ModelSource.SystemData, "inputBeam")).Json;
            c.Out.InputBeam = ibj;
            if (btMode != "off" && btMode != "false" && ibj != null)
            {
                c.Track = Optics.BeamState.FromGaussianSpec(ibj, lambda0);
                if (c.Track != null) c.Out.Notes.Add("Gaussian beam tracking from the input beam: " + c.Track.Describe() + " (elements without a beam of their own use the tracked beam).");
            }
            string stMode = run.Physics.SpatioTemporal ?? "auto";
            if (c.Track != null && stMode != "off")
            {
                c.StcTrack = true;
                bool traced = sys.Elements.Any(el => el.Json.Has("groupDelayS"));
                c.StcPhase = stMode == "on" || (stMode == "auto" && !traced);
                c.StcProfile = stMode == "profile";
                if (stMode == "auto" && traced) c.Out.Notes.Add("spatio-temporal couplings are tracked but their group-delay dispersion is not applied: the system has traced group delays (groupDelayS), which already contain it (physics.spatioTemporal = \"on\" applies it).");
            }
            if ((btMode == "on" || btMode == "true") && c.Track == null)
                c.Out.Warnings.Add("physics.beamTracking is on but there is no Gaussian inputBeam to start from (give inputBeam {\"kind\": \"gaussian\", \"w0M\": ..., \"zWaistM\": ...}).");
            c.Out.BeamAtInput = c.Track?.Clone();

            // ---- graph: order, ports, alerts
            c.Out.Graph = SystemGraph.Build(sys);
            c.Out.Warnings.AddRange(c.Out.Graph.Warnings);
            var order = c.Out.Graph.IsBranched
                ? c.Out.Graph.Stages.SelectMany(s => s.Ids).Select(id => sys.Elements.First(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase))).ToList()
                : sys.Elements;
            var beamAfter = new Dictionary<string, (Optics.BeamState track, double omega0)>(StringComparer.OrdinalIgnoreCase);

            // ---- elements
            for (int i = 0; i < order.Count; i++)
            {
                var e = order[i];
                if (c.Out.Graph.IsBranched)
                {
                    // each element continues from the beam on its first linked input
                    var linked = c.Out.Graph.Edges.Where(x => string.Equals(x.To, e.Id, StringComparison.OrdinalIgnoreCase) && beamAfter.ContainsKey(x.From)).ToList();
                    string mainPort = Ports.Inputs(e).FirstOrDefault();
                    var edge = linked.FirstOrDefault(x => string.Equals(x.ToPort, mainPort, StringComparison.OrdinalIgnoreCase)) ?? linked.FirstOrDefault();
                    if (edge != null) { c.Track = beamAfter[edge.From].track?.Clone(); c.Omega0 = c.PortOmega[edge.From + ":" + edge.FromPort]; c.TiltX = c.PortTiltX[edge.From + ":" + edge.FromPort]; }
                    else if (i > 0) { c.Track = c.Out.BeamAtInput?.Clone(); c.Omega0 = c.Out.RequestedOmega0; c.TiltX = 0; }
                }
                CompiledElement ce;
                try
                {
                    // a tapered fibre is compiled as a chain of uniform segments (Engine/CompilerFiberTaper.cs); the last carries the element's id
                    var parts = TaperSegments(c, e);
                    if (parts == null) ce = CompileElement(c, e);
                    else
                    {
                        ce = null;
                        foreach (var se in parts)
                        {
                            if (ce != null) c.Out.Elements.Add(ce);
                            ce = CompileElement(c, se);
                            if (!ReferenceEquals(se, parts[parts.Count - 1])) { ce.Id = se.Id; }
                            else ce.Id = e.Id;
                        }
                    }
                }
                catch (JsonException ex) { throw new ModelException("Element '" + e.Id + "' (" + e.Type + "): " + ex.Message, ex); }
                catch (ArgumentException ex) { throw new ModelException("Element '" + e.Id + "' (" + e.Type + "): " + ex.Message, ex); }
                c.Out.Elements.Add(ce);
                // nominal carrier after this element (SHG, idler output...): later elements default to it
                if (ce.Active != null && !double.IsNaN(ce.Active.OutputOmega0) && ce.Active.OutputOmega0 > 0) c.Omega0 = ce.Active.OutputOmega0;
                beamAfter[e.Id] = (c.Track, c.Omega0);
                // each output port's carrier: a crystal's outputs differ, every other element has one
                var crystal = ce.Active as Crystals.CrystalElement;
                if (crystal != null && crystal.PortTiltXRad.TryGetValue("out", out double crystalTilt)) c.TiltX = crystalTilt;
                c.TiltX += e.Json.GetDouble("tiltXRad", 0);
                // a wedge between an element's faces deviates the beam (a prism's deviation belongs to the unfolded beam path and is only reported)
                if (ce.Faces != null && ce.Faces.Tilted && !string.Equals(e.Type, "prism", StringComparison.OrdinalIgnoreCase)) c.TiltX += ce.Faces.DeviationRad;
                foreach (var port in Ports.Outputs(e)) { c.PortOmega[e.Id + ":" + port] = c.Omega0; c.PortTiltX[e.Id + ":" + port] = c.TiltX; }
                // a crystal's ports differ in colour and, for crossing beams, in direction
                if (crystal != null)
                {
                    foreach (var kv in crystal.PortOmega) c.PortOmega[e.Id + ":" + kv.Key] = kv.Value;
                    foreach (var kv in crystal.PortTiltXRad) c.PortTiltX[e.Id + ":" + kv.Key] = kv.Value;
                }
            }
            foreach (var loop in c.Out.Graph.Stages.Where(s => s.Loop != null).Select(s => s.Loop))
                if (loop.Members.All(id => c.Out.Elements.First(x => string.Equals(x.Id, id, StringComparison.OrdinalIgnoreCase)).GroupDelayAt(c.Out.RequestedOmega0) == 0))
                    throw new JsonException("The loop entered at '" + loop.Entry + "' has no delay around it: give it a path.");
            WarnContextualMaterialsOutsideBulk(c);
            var ids = c.Out.Elements.GroupBy(x => x.Id, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
            if (ids.Count > 0) c.Out.Warnings.Add("Duplicate element ids: " + string.Join(", ", ids) + " (overrides and probes address the first match).");

            // ---- probes and instruments
            var instrumentAt = new HashSet<string>(run.Instruments.Select(o => o.GetString("at", "end")), StringComparer.OrdinalIgnoreCase);
            var enabled = c.Out.Elements.Where(x => x.Enabled).ToList();
            for (int i = 0; i < c.Out.Elements.Count; i++)
            {
                var ce = c.Out.Elements[i];
                bool last = enabled.Count > 0 && ReferenceEquals(ce, enabled[enabled.Count - 1]);
                ce.Probe = ce.Enabled && (run.IsProbe(ce.Id, last) || instrumentAt.Contains(ce.Id));
            }
            foreach (var at in instrumentAt)
                if (at != "end" && at != "input" && at.IndexOf('#') < 0 && at.IndexOf(':') < 0 && c.Out.Elements.All(x => !string.Equals(x.Id, at, StringComparison.OrdinalIgnoreCase)))
                    c.Out.Warnings.Add("Instrument location \"" + at + "\" matches no element id.");

            // ---- grid & pulse (at the run pulse's own carrier, not the nominal carrier at the end of the system)
            c.Omega0 = c.Out.RequestedOmega0;
            BuildGridAndPulse(c);

            // ---- field mode per nonlinear segment
            string fm = (run.Physics.FieldMode ?? "auto").ToLowerInvariant();
            foreach (var ce in c.Out.Elements.Where(x => x.Nonlinear != null))
            {
                ce.Nonlinear.CarrierResolved = fm == "carrier" || (fm == "auto" && ce.Nonlinear.Medium.NeedsCarrierResolution);
                // WP X2: a cubic-anisotropic Kerr medium runs the vector (x, y) carrier-resolved form, which takes Kerr and Raman only
                var vwhy = ce.Nonlinear.CarrierResolved && ce.Nonlinear.Medium.HasCubicAnisotropy ? FieldProblem.VectorResponseReason(ce.Nonlinear.Medium) : null;
                if (vwhy != null)
                    throw new ModelException("element '" + ce.Id + "': carrier-resolved propagation in a cubic-anisotropic Kerr medium (XPW) is vector and takes the Kerr and Raman responses only, plus the built-in plasma; "
                        + "this element has " + vwhy + " (" + string.Join(", ", ce.Nonlinear.Medium.ExtraResponses.Select(r => r.Description).Concat(ce.Nonlinear.Medium.Rotational != null ? new[] { "rotational Raman" } : new string[0]))
                        + "). Use physics.fieldMode \"envelope\", remove that response, or remove kerrAnisotropy.");
                if (ce.Nonlinear.Medium.HasKerrSpectrum) ReportKerrSpectrumRange(c, ce, ce.Nonlinear.Medium);
                if (!ce.Nonlinear.CarrierResolved && ce.Nonlinear.TiltedPulseFront)
                    throw new ModelException("element '" + ce.Id + "': pulseFrontTiltDeg needs carrier-resolved propagation (physics.fieldMode \"carrier\" or \"auto\"); the envelope model has no THz.");
                if (!ce.Nonlinear.CarrierResolved && ce.Nonlinear.ThzSplitRad > 0)
                    c.Out.Notes.Add("element " + ce.Id + ": the THz split acts in carrier-resolved propagation only (physics.fieldMode \"carrier\"); the envelope model has no THz output");
                if (ce.Nonlinear.CarrierResolved && !ce.Nonlinear.Medium.ReplaceKerr && (ce.Nonlinear.Medium.N4 != 0 || ce.Nonlinear.Medium.N6 != 0))
                {
                    int need = ce.Nonlinear.Medium.N6 != 0 ? 7 : 5;
                    if (run.Physics.FieldHarmonic < need)
                        c.Out.Notes.Add("element " + ce.Id + ": carrier-resolved higher-order Kerr makes harmonic " + need.ToString(CultureInfo.InvariantCulture) + "; physics.fieldHarmonic " + run.Physics.FieldHarmonic.ToString("G4", CultureInfo.InvariantCulture)
                            + " may fold it back onto the pulse (raise it to " + need.ToString(CultureInfo.InvariantCulture) + " where the harmonics matter)");
                }
                if (ce.Nonlinear.CarrierResolved && !ce.Nonlinear.Medium.HasCubicAnisotropy && Math.Abs(c.Out.Input.Ay.Sum(z => z.Magnitude)) > 0 && !FieldProblem.UsesVectorForPlasma(ce.Nonlinear.Medium))
                {
                    var why2 = ce.Nonlinear.Medium.ExtraResponses.Any(r => r is PlasmaResponse) ? FieldProblem.VectorResponseReason(ce.Nonlinear.Medium) : null;
                    c.Out.Warnings.Add("Element '" + ce.Id + "': carrier-resolved propagation is scalar (x); the y component is propagated linearly only" + (why2 != null ? " (the plasma could use both components, but " + why2 + "; use linear polarisation along x, physics.fieldMode \"envelope\", or remove that term)" : "") + ".");
                }
            }

            CompileThz(c);

            foreach (var r in c.Ov.Rules.Where(r => !c.Used.Contains(r) && string.Equals(r.Property, "population", StringComparison.OrdinalIgnoreCase)))
                throw new ModelException("Override " + r.Target + " / population (" + r.Origin + ") matched no element that takes a population: a population acts in bulk elements (plates, windows, rods, gaps; the 1-D and spatial models) and, with \"layer\", in the layers of a mirror or an interface in reflection (carriers.model \"level1.5\"); crystals, fibres, gain media and coatings in transmission do not take populations in this version. Check the target and, for a layer, the element and \"face\".");
            foreach (var r in c.Ov.Rules)
                if (!c.Used.Contains(r) && !r.Target.StartsWith("material:", StringComparison.OrdinalIgnoreCase))
                    c.Out.Warnings.Add("Override " + r.Target + " / " + r.Property + " (" + r.Origin + ") matched nothing.");
            foreach (var kv in c.Out.Materials)
                foreach (var p in kv.Value.Provenance)
                    c.Out.Provenance.Record("material:" + kv.Key, p.Key, p.Value.Value, p.Value.Source, p.Value.Origin);
            foreach (var r in c.Ov.Rules.Where(r => r.Target.StartsWith("material:", StringComparison.OrdinalIgnoreCase)))
                if (!c.Out.Materials.Keys.Any(k => r.Matches("material", k, null)))
                    c.Out.Warnings.Add("Override " + r.Target + " / " + r.Property + " (" + r.Origin + "): material not used in this system.");
            // strict materials: a run built on catalogue values that are not verified is refused (physics.strictMaterials or ULTRAFAST_STRICT_MATERIALS=1)
            if (run.Physics.StrictMaterials || Environment.GetEnvironmentVariable("ULTRAFAST_STRICT_MATERIALS") == "1")
            {
                var allowed = run.Physics.StrictMaterialsAllow;
                bool Accepted(string path) => allowed.Any(a => path.Equals(a, StringComparison.OrdinalIgnoreCase) || path.StartsWith(a.TrimEnd('.') + ".", StringComparison.OrdinalIgnoreCase));
                var open = c.Out.Provenance.UnverifiedInputs.Where(u => u.Catalogue.Status != CatalogueStatus.Verified && !Accepted(u.Catalogue.Path)).ToList();
                if (open.Count > 0)
                    throw new ModelException("strict materials: the run uses " + open.Count + " catalogue value" + (open.Count == 1 ? "" : "s") + " that " + (open.Count == 1 ? "is" : "are") + " not verified:\n  "
                        + string.Join("\n  ", open.Select(u => u.Material + "." + u.Property.Replace(" (catalogue)", "") + " [" + u.Catalogue.Path + "] " + u.Catalogue.Status.ToString().ToLowerInvariant() + ": " + u.Catalogue.Source))
                        + "\nOverride each value (docs/reference/materials.md#the-material-catalogue), put a verified one in your own catalogue file, , accept one by its path in physics.strictMaterialsAllow, or switch physics.strictMaterials off.");
            }
            // memory: the estimate is a note; above compute.memoryLimitBytes the run is refused, above 80 % of the free memory it is a warning
            c.Out.Memory = MemoryEstimate.Of(c.Out);
            c.Out.Notes.Add(c.Out.Memory.Summary());
            var memMsg = c.Out.Memory.Check(run.MemoryLimitBytes, out bool memError);
            if (memMsg != null)
            {
                if (memError) throw new ModelException("memory limit: " + memMsg);
                c.Out.Warnings.Add("Memory: " + memMsg);
            }
            return c.Out;
        }

        private static CompilerServices Services(Ctx c) => new CompilerServices
        {
            System = c.Sys, Run = c.Run, CompiledFn = () => c.Out, Registry = c.Reg, Provenance = c.Out.Provenance, Omega0 = c.Omega0, Warnings = c.Out.Warnings, Notes = c.Out.Notes,
            TiltXRad = c.TiltX,
            FedTiltX = (id, port) =>
            {
                var edge = c.Out.Graph.Edges.FirstOrDefault(x => string.Equals(x.To, id, StringComparison.OrdinalIgnoreCase) && string.Equals(x.ToPort, port, StringComparison.OrdinalIgnoreCase));
                return edge != null && c.PortTiltX.TryGetValue(edge.From + ":" + edge.FromPort, out double t) ? t : double.NaN;
            },
            FedCarrier = (id, port) =>
            {
                var edge = c.Out.Graph.Edges.FirstOrDefault(x => string.Equals(x.To, id, StringComparison.OrdinalIgnoreCase) && string.Equals(x.ToPort, port, StringComparison.OrdinalIgnoreCase));
                return edge != null && c.PortOmega.TryGetValue(edge.From + ":" + edge.FromPort, out double w) ? w : double.NaN;
            },
            MaterialLookup = n => GetMaterial(c, n),
            NumFn = (e, k, f) => Num(c, e, k, f), StrFn = (e, k, f) => Str(c, e, k, f), FindFn = (e, k) => Find(c, e, k),
            PropertiesFn = e => ReadSpatialProperties(c, e),
            FieldFn = (e, k, neutral) => ResolveField(c, e, k, neutral, out _, out _),
            TrackedFn = n => TrackedBeam(c, n),
            TrackFn = () => c.Track,
            SetTrackFn = t => c.Track = t,
            CompileFn = (e, prefix, onBeam) =>
            {
                var se = new SystemElement { Type = e.GetRequiredString("type", prefix), Id = prefix + "." + (e.GetString("id") ?? "e"), Label = e.GetString("label"), Json = e };
                CompiledElement ce;
                var saved = c.Track; if (!onBeam) c.Track = null;   // nested (cavity) elements are not on the main beam path
                try { ce = CompileElement(c, se); }
                catch (JsonException ex) { throw new JsonException("cavity element '" + se.Id + "': " + ex.Message); }
                finally { if (!onBeam) c.Track = saved; }
                if (ce.Nonlinear != null)
                {
                    string fm = (c.Run.Physics.FieldMode ?? "auto").ToLowerInvariant();
                    ce.Nonlinear.CarrierResolved = fm == "carrier" || (fm == "auto" && ce.Nonlinear.Medium.NeedsCarrierResolution);
                }
                return ce;
            }
        };

        // ================================================================================== materials

        /// <summary>The index model of an air specification: any registered "index" kind (e.g. the hitran plugin's), else Ciddor
        /// from temperatureC, pressurePa, humidity (0..1) and co2ppm.</summary>
        private static IRefractiveIndex AirIndexFrom(Ctx c, JsonObject airSpec, string origin)
        {
            var js = airSpec.Has("kind") ? airSpec : new JsonObject().Set("kind", "ciddor").Set("temperatureC", airSpec.GetDouble("temperatureC", 20)).Set("pressurePa", airSpec.GetDouble("pressurePa", 101325)).Set("humidity", airSpec.GetDouble("humidity", 0)).Set("co2ppm", airSpec.GetDouble("co2ppm", 450));
            return c.Reg.Create<IRefractiveIndex>("index", ModelSpec.FromJson(js, ModelSource.SystemData, origin));
        }

        /// <summary>The index model of humid air at a state: the environment's air block (an index model such as the hitran plugin's, or Ciddor) given this state.</summary>
        private static IRefractiveIndex AirIndexFor(Ctx c, GasState st)
        {
            var spec = new JsonObject();
            var envAir = (c.Sys.Environment ?? new JsonObject()).GetObject("air");
            if (envAir != null) foreach (var kv in envAir) if (kv.Key != "applyToGaps") spec.Set(kv.Key, kv.Value);
            spec.Set("temperatureC", st.TemperatureK - 273.15).Set("pressurePa", st.PressurePa).Set("humidity", st.ResolvedHumidity).Set("co2ppm", st.Co2Ppm);
            return AirIndexFrom(c, spec, "environment");
        }

        /// <summary>The gas of an element that the environment (state keys, regions) or the gap's own air block puts in it; null when none applies
        /// (the element keeps its old material). Reports the state once per distinct state in the run notes.</summary>
        private static Material EnvironmentGasFor(Ctx c, SystemElement e, bool isGap, out GasState state)
        {
            state = null;
            if (c.EnvSet == null) return null;
            var z = c.ElementZ.TryGetValue(e.Id, out var zz) ? zz : (0.0, 0.0);
            var gapAir = isGap && e.Json.Has("air") && e.Json["air"].Kind == JsonKind.Object ? e.Json.GetObject("air") : null;
            var envAir = (c.Sys.Environment ?? new JsonObject()).GetObject("air");
            state = c.EnvSet.StateFor(e.Id, z.Item1, z.Item2, envAir, gapAir, c.Out.Warnings, out var regions);
            if (state == null) return null;
            var m = EnvironmentSetting.Build(state, st => AirIndexFor(c, st));
            foreach (var w in m.Warnings) { string ww = "environment of " + e.Id + ": " + w; if (!c.Out.Warnings.Contains(ww)) c.Out.Warnings.Add(ww); }
            if (state.IsAir) { m.Name = "Air"; UseEnvironmentAir(m, m.Index); }
            else m.Provenance["index"] = (m.Index.Description, ModelSource.SystemData, "system environment");
            double L = e.Json.GetDouble("lengthM", 0);
            string note = "environment of " + e.Id + (regions != null ? " (region " + regions + ")" : "") + ": " + state.Describe()
                + (state.IsAir ? "; water column " + (state.WaterDensityM3 * L).ToString("G4", CultureInfo.InvariantCulture) + " 1/m^2" : "")
                + (state.IsAir ? "" : (c.Sys.Environment?.GetObject("air")?.Has("kind") == true ? "; the lines of environment.air (kind " + c.Sys.Environment.GetObject("air").GetString("kind") + ") belong to air and are not used in this gas" : ""));
            if (c.EnvNoted.Add(e.Id)) c.Out.Notes.Add(note);
            return m;
        }

        private static void UseEnvironmentAir(Material m, IRefractiveIndex index)
        {
            m.Index = index;
            if (index is IAttenuation att) m.Attenuation = att;
            m.Provenance["index"] = (index.Description, ModelSource.SystemData, "system environment.air");
        }

        /// <summary>The air of one gap: environment.air (if any) with the gap's own "air" keys on top.</summary>
        private static Material GapAir(Ctx c, SystemElement e)
        {
            var merged = new JsonObject();
            var envAir = (c.Sys.Environment ?? new JsonObject()).GetObject("air");
            if (envAir != null) foreach (var kv in envAir) if (kv.Key != "applyToGaps") merged.Set(kv.Key, kv.Value);
            foreach (var kv in e.Json.GetObject("air")) merged.Set(kv.Key, kv.Value);
            var m = MaterialLibrary.BuiltIn("Air"); m.Name = "Air";
            UseEnvironmentAir(m, AirIndexFrom(c, merged, "element " + e.Id + ".air"));
            m.Provenance["index"] = (m.Index.Description, ModelSource.SystemData, "element " + e.Id + ".air");
            return m;
        }

        private static Material GetMaterial(Ctx c, string name)
        {
            if (string.IsNullOrWhiteSpace(name)) name = "Air";
            if (c.Out.Materials.TryGetValue(name, out var m)) return m;
            JsonObject def = null;
            foreach (var kv in c.Sys.Materials) if (string.Equals(kv.Key, name, StringComparison.OrdinalIgnoreCase)) { def = kv.Value.AsObject(); break; }
            if (def != null) m = MaterialLibrary.FromJson(name, def, c.Reg, n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase) ? null : GetMaterial(c, n), ModelSource.SystemData, "system materials." + name);
            else
            {
                m = MaterialLibrary.BuiltIn(name);
                m.Name = name;
                if (c.EnvAirInGaps && string.Equals(MaterialLibrary.Canonical(name), "Air", StringComparison.OrdinalIgnoreCase)) UseEnvironmentAir(m, c.EnvAir.Index);
            }
            ApplyMaterialOverrides(c, m, name);
            foreach (var w in m.Warnings) if (!c.Out.Warnings.Contains(w)) c.Out.Warnings.Add("material '" + name + "': " + w);
            c.Out.Materials[name] = m;
            return m;
        }

        /// <summary>Material-targeted overrides (rules that name <paramref name="ruleName"/>): the replace rules lowest source first so higher
        /// sources win, then the add / transform rules of index and attenuation on top of the result (docs/reference/models.md#modes).</summary>
        private static void ApplyMaterialOverrides(Ctx c, Material m, string ruleName)
        {
            string name = ruleName;
            foreach (var r in c.Ov.Rules.Where(r => r.Mode == OverrideMode.Replace && !r.IsLayerRule && r.Matches("material", name, null)).OrderBy(r => r.Source).ThenBy(r => r.Order))
            {
                var o = new JsonObject();
                string key = r.Property;
                if (string.Equals(key, "index", StringComparison.OrdinalIgnoreCase) && r.Model != null) o.Set("index", r.RawValue);
                else o.Set(key, r.RawValue);
                MaterialLibrary.Apply(m, o, c.Reg, r.Source, r.Origin);
                c.Used.Add(r);
            }
            foreach (var prop in new[] { "index", "attenuation" })
            {
                var rules = c.Ov.FindModifiers("material", name, null, prop);
                if (rules.Count == 0) continue;
                var mods = rules.Select(r => ValueModifier.Create(r, prop, c.Reg)).ToList();
                var top = rules.OrderBy(r => r.Source).ThenBy(r => r.Order).Last();
                (string Value, ModelSource Source, string Origin) had = m.Provenance.TryGetValue(prop, out var p0) ? p0 : (prop == "index" ? m.Index.Description : m.Attenuation?.Description ?? "none", ModelSource.MaterialDefault, "built-in library");
                string desc;
                if (prop == "index")
                {
                    // k_engine comes from the material's attenuation; an "exprIm" makes the modified index the material's absorption
                    // (alpha = 2 omega k / c), as a replace-mode index that gives both n and alpha does (MaterialLibrary.Apply)
                    m.Index = ModifiedIndex.Wrap(m.Index, mods, m.Attenuation);
                    desc = m.Index.Description;
                    if (m.Index is ModifiedIndex mi && mi.ChangesAttenuation)
                    {
                        m.Attenuation = (IAttenuation)m.Index;
                        var srcA = had.Source > top.Source ? had.Source : top.Source;
                        m.Provenance["attenuation"] = (m.Attenuation.Description, srcA, string.Join("; ", rules.Where(r => mods[rules.IndexOf(r)].HasImaginary).Select(r => r.Origin)));
                    }
                }
                else { m.Attenuation = ModifiedAttenuation.Wrap(m.Attenuation, mods); desc = m.Attenuation.Description; }
                // the modified value takes the highest source of its parts: a modified index from an override beats traced group-delay data
                var src = had.Source > top.Source ? had.Source : top.Source;
                m.Provenance[prop] = (desc, src, string.Join("; ", new[] { had.Origin }.Concat(rules.Select(r => r.Origin))));
                foreach (var r in rules) WarnModifier(c, r, "material " + (m.Name ?? name), desc);
            }
            // n2: one number at the run's carrier (lambda0 / omega0 of the input pulse; an element rule sees the element's carrier)
            {
                var rules = c.Ov.FindModifiers("material", name, null, "n2");
                if (rules.Count > 0)
                {
                    double w0 = c.Out.RequestedOmega0 > 0 ? c.Out.RequestedOmega0 : c.Omega0;
                    (string Value, ModelSource Source, string Origin) had = m.Provenance.TryGetValue("n2", out var p0) ? p0 : (m.N2.ToString("G4", CultureInfo.InvariantCulture) + " m^2/W", ModelSource.MaterialDefault, "built-in library");
                    m.N2 = ScalarModifiers.Resolve(m.N2, rules, w0, c.Reg, null, out string how);
                    var top = rules.Last();
                    string desc = m.N2.ToString("G6", CultureInfo.InvariantCulture) + " m^2/W (" + had.Value + " + " + how + ")";
                    m.Provenance["n2"] = (desc, had.Source > top.Source ? had.Source : top.Source, string.Join("; ", new[] { had.Origin }.Concat(rules.Select(r => r.Origin))));
                    foreach (var r in rules) WarnModifier(c, r, "material " + (m.Name ?? name), desc);
                }
            }
            // plasma inputs of a solid (bandGapEv, effectiveMass, neutralDensityM3, collisionTimeS, recombinationTimeS): add / transform on the
            // catalogue value (the replace rules were applied above); a material without band-gap data has no base for them
            foreach (var key in MaterialLibrary.IonizationKeys)
            {
                var rules = c.Ov.FindModifiers("material", name, null, key);
                if (rules.Count == 0) continue;
                var d = MaterialLibrary.IonizationCopy(m, key);
                if ((m.Ionization ?? SolidIonizationData.For(m.Name)) == null && !m.Provenance.ContainsKey(key))
                    throw new ModelException(rules[0].Origin + ": mode " + OverrideRule.ModeName(rules[0].Mode) + " on " + key + " of material " + (m.Name ?? name) + " needs a base value, and the material has no ionization data in the catalogue. Use mode replace with the number (plus bandGapEv, effectiveMass and neutralDensityM3).");
                double w0 = c.Out.RequestedOmega0 > 0 ? c.Out.RequestedOmega0 : c.Omega0;
                double v = ScalarModifiers.Resolve(MaterialLibrary.GetIonization(d, key), rules, w0, c.Reg, null, out string how);
                CheckWhole(key, v, rules.Last(), "material " + name);
                MaterialLibrary.SetIonization(d, key, v);
                m.Ionization = d;
                var top = rules.Last();
                m.Provenance[key] = (v.ToString("G6", CultureInfo.InvariantCulture) + " (" + how + ")", top.Source, string.Join("; ", rules.Select(r => r.Origin)));
                foreach (var r in rules) WarnModifier(c, r, "material " + (m.Name ?? name), key + " = " + v.ToString("G6", CultureInfo.InvariantCulture) + " (" + how + ")");
            }
            // raman in add mode: the added kernels and the material's own, each at unit integral, averaged (fR stays the material's)
            {
                var rules = c.Ov.FindModifiers("material", name, null, "raman");
                if (rules.Count > 0)
                {
                    m.Raman = AddDelayedResponses(c, m.Raman, rules);
                    var top = rules.Last();
                    (string Value, ModelSource Source, string Origin) had = m.Provenance.TryGetValue("raman", out var p0) ? p0 : ("", ModelSource.MaterialDefault, "built-in library");
                    string desc = m.Raman.Description + ", fR = " + m.RamanFraction.ToString("G3", CultureInfo.InvariantCulture);
                    m.Provenance["raman"] = (desc, had.Source > top.Source ? had.Source : top.Source, string.Join("; ", new[] { had.Origin }.Concat(rules.Select(r => r.Origin))));
                    foreach (var r in rules) WarnModifier(c, r, "material " + (m.Name ?? name), desc);
                }
            }
        }

        /// <summary>Mark an add / transform rule used and give its one "User override active" warning.</summary>
        private static void WarnModifier(Ctx c, OverrideRule r, string where, string desc)
        {
            c.Used.Add(r);
            if (c.ModifierWarned.Add(r))
                c.Out.Warnings.Add("User override active: " + r.Target + " / " + r.Property + " (" + OverrideRule.ModeName(r.Mode) + ", " + r.Origin + ") on " + where + ": " + desc + ".");
        }

        /// <summary>A Raman response with add-mode responses (<see cref="ModifiedDelayedResponse"/>).</summary>
        private static IDelayedResponse AddDelayedResponses(Ctx c, IDelayedResponse b, IReadOnlyList<OverrideRule> rules)
        {
            var added = new List<IDelayedResponse>(); var weights = new List<double>();
            foreach (var r in rules)
            {
                if (r.Model == null || r.RawValue.Kind == JsonKind.Bool) throw new ModelException(r.Origin + ": mode add on raman needs a delayed-response model (for example {\"kind\": \"dampedOscillator\", ...}).");
                var h = c.Reg.Create<IDelayedResponse>("delayedResponse", r.Model) ?? throw new ModelException(r.Origin + ": mode add on raman needs a delayed-response model with a kernel; kind " + r.Model.Kind + " has none.");
                added.Add(h); weights.Add(r.Weight);
            }
            return added.Count == 0 ? b : new ModifiedDelayedResponse(b, added, weights);
        }

        /// <summary>A scalar element property with the add / transform rules of that element applied (n2; the carrier of the element).</summary>
        private static double ResolveScalar(Ctx c, SystemElement e, string property, double value, ref ModelSource src, out string how)
        {
            how = null;
            var rules = c.Ov.FindModifiers("element", e.Id, e.Type, property);
            if (rules.Count == 0) return value;
            value = ScalarModifiers.Resolve(value, rules, c.Omega0, c.Reg, e.Id, out how);
            CheckWhole(property, value, rules.Last(), e.Id);
            var top = rules.Last();
            if (top.Source > src) src = top.Source;
            foreach (var r in rules) WarnModifier(c, r, "element " + e.Id, value.ToString("G6", CultureInfo.InvariantCulture) + " (" + how + ")");
            return value;
        }

        /// <summary>The rules on property "ionizationRate" that address element <paramref name="e"/> (by id or type), its material or global,
        /// applied to the channels of <paramref name="pr"/>: per channel the winning replace rule (highest source, the later one on a tie), then the add
        /// and transform rules in order. A rule without "channel" acts on every channel; a channel the plasma does not have is an error listing the
        /// channels. Each rule warns once ("User override active") and is recorded in the provenance; a rate that keeps the element off the device
        /// (a model function, a rate of time or position) gives a note naming it.</summary>
        private static void ApplyIonizationRateRules(Ctx c, SystemElement e, Material m, PlasmaResponse pr, CompiledElement ce)
        {
            const string prop = "ionizationRate";
            var rules = c.Ov.Rules.Where(r => !r.IsLayerRule && string.Equals(r.Property, prop, StringComparison.OrdinalIgnoreCase)
                && (r.Matches("element", e.Id, e.Type) || r.Matches("material", m.Name, null) || r.Matches("global", null, null))).ToList();
            if (rules.Count == 0) return;
            foreach (var r in rules)
            {
                c.Used.Add(r);
                if (r.Channel != null && !pr.Channels.Any(ch => string.Equals(ch.Name, r.Channel, StringComparison.OrdinalIgnoreCase)))
                    throw new ModelException(r.Origin + ": ionizationRate channel \"" + r.Channel + "\" is not a channel of the plasma in element " + e.Id + " (material " + m.Name + "). Channels: "
                        + string.Join(", ", pr.Channels.Select(ch => ch.Name)) + " (a gas: its species; a solid: the material name).");
            }
            string Fingerprint(string name)
            {
                var spec = (c.Run.Signals ?? new List<SignalSpec>()).LastOrDefault(x => x.Name == name) ?? c.Sys.Signals.LastOrDefault(x => x.Name == name);
                return spec != null ? spec.Fingerprint() : name;
            }
            double n0 = pr.N0;
            foreach (var ch in pr.Channels)
            {
                var mine = rules.Where(r => r.Channel == null || string.Equals(r.Channel, ch.Name, StringComparison.OrdinalIgnoreCase)).ToList();
                if (mine.Count == 0) continue;
                OverrideRule rep = null;
                foreach (var r in mine) if (r.Mode == OverrideMode.Replace && (rep == null || r.Source >= rep.Source)) rep = r;
                var ordered = mine.Where(r => r.Mode != OverrideMode.Replace).OrderBy(r => r.Source).ThenBy(r => r.Order).ToList();
                if (rep != null) ordered.Insert(0, rep);
                foreach (var r in mine.Where(r => r.Mode == OverrideMode.Replace && r != rep))
                    c.Out.Warnings.Add("ionizationRate rule " + r.Target + " (" + r.Origin + ") on channel " + ch.Name + " of element " + e.Id + " is shadowed by the replace rule of " + rep.Origin + ".");
                string builtIn = ch.Rate.Description;
                foreach (var r in ordered)
                {
                    ch.Rate = ExpressionIonizationRate.Create(r, ch, ch.Rate, c.Omega0, n0, c.Reg, Fingerprint);
                    WarnModifier(c, r, "element " + e.Id + " channel " + ch.Name, ch.Rate.Description);
                }
                var top = ordered.Last();
                var pe = c.Out.Provenance.Record("element:" + e.Id, prop + " " + ch.Name, ch.Rate.Description, ordered.Max(r => r.Source), string.Join("; ", ordered.Select(r => r.Origin)));
                pe.Shadowed.Add("built-in: " + builtIn);
                if (ch.Rate is ExpressionIonizationRate u)
                {
                    if (u.ReadsSignals != null) pr.Signals = u.ReadsSignals;
                    if (u.DeviceReason != null) ce.Notes.Add("ionizationRate: " + u.DeviceReason);
                }
            }
        }

        /// <summary>A plasma and the populations coupled to it persist together or not at all: one without the other would break the count of
        /// electrons between the gas and the states. Their scope and dark time are the plasma's.</summary>
        private static void CheckCoupledPersist(SystemElement e, PlasmaPersistence plasma, List<PopulationResponse> coupled)
        {
            foreach (var p in coupled)
            {
                var m = p.Model;
                string who = "element " + e.Id + ": population " + m.Label + " (couplesTo plasma)";
                if (plasma == null)
                {
                    if (m.Persist) throw new ModelException(who + " has \"persist\" but the plasma does not: the electron density would reset while the states persist. Add ionization.persist with the same scope, or remove persist.");
                    continue;
                }
                if (!m.Persist) throw new ModelException(who + " does not persist but ionization.persist keeps the plasma: the density would persist while the states reset. Give the population \"persist\" with the same scope, or remove ionization.persist.");
                if (m.PersistByLabel != plasma.ByLabel) throw new ModelException(who + ": persist.scope must be the scope of ionization.persist (\"" + (plasma.ByLabel ? "label" : "element") + "\"): the states are kept with the plasma.");
                if (!double.IsNaN(m.DarkTimeS) && m.DarkTimeS != plasma.DarkTimeS) throw new ModelException(who + ": persist.darkTimeS differs from ionization.persist.darkTimeS; the states and the plasma cross one dark gap. Give the same value, or leave the population's out.");
                if (plasma.DiffusionM2PerS > 0) throw new ModelException(who + ": ionization.diffusionM2PerS cannot be used with it (the states do not move, so diffusing electrons and ions would separate from the electrons the states hold). Remove diffusionM2PerS or couplesTo.");
                if (m.ReadsSignals) throw new ModelException(who + " reads signals: ionization.persist cannot evaluate it over the dark gap (a signal is known in the time window only). Remove persist, or write the rates without signals.");
            }
        }

        /// <summary>The rules on properties "recombination" (alias "trapping") and "avalanche" that address element <paramref name="e"/> (by id or
        /// type), its material or global, as state-dependent rates of the plasma <paramref name="pr"/> (Physics/UserPlasmaRates.cs): per property the
        /// winning replace rule (highest source, the later one on a tie), then the add and transform rules in order. Each rule warns once ("User
        /// override active") and is recorded in the provenance; the element runs on the CPU (a note names the hook).</summary>
        private static void ApplyStateRateRules(Ctx c, SystemElement e, Material m, PlasmaResponse pr, CompiledElement ce)
        {
            string Fingerprint(string name)
            {
                var spec = (c.Run.Signals ?? new List<SignalSpec>()).LastOrDefault(x => x.Name == name) ?? c.Sys.Signals.LastOrDefault(x => x.Name == name);
                return spec != null ? spec.Fingerprint() : name;
            }
            foreach (var kind in new[] { StateRateKind.Recombination, StateRateKind.Avalanche, StateRateKind.CollisionRate })
            {
                string[] props = kind == StateRateKind.Recombination ? new[] { "recombination", "trapping" } : kind == StateRateKind.CollisionRate ? new[] { "collisionRate" } : new[] { "avalanche" };
                var mine = c.Ov.Rules.Where(r => !r.IsLayerRule && props.Any(p => string.Equals(r.Property, p, StringComparison.OrdinalIgnoreCase))
                    && (r.Matches("element", e.Id, e.Type) || r.Matches("material", m.Name, null) || r.Matches("global", null, null))).ToList();
                if (mine.Count == 0) continue;
                OverrideRule rep = null;
                foreach (var r in mine) if (r.Mode == OverrideMode.Replace && (rep == null || r.Source >= rep.Source)) rep = r;
                var ordered = mine.Where(r => r.Mode != OverrideMode.Replace).OrderBy(r => r.Source).ThenBy(r => r.Order).ToList();
                if (rep != null) ordered.Insert(0, rep);
                foreach (var r in mine.Where(r => r.Mode == OverrideMode.Replace && r != rep))
                {
                    c.Used.Add(r);
                    c.Out.Warnings.Add(props[0] + " rule " + r.Target + " (" + r.Origin + ") on element " + e.Id + " is shadowed by the replace rule of " + rep.Origin + ".");
                }
                var hooks = pr.Hooks ?? (pr.Hooks = new PlasmaRateHooks());
                var list = kind == StateRateKind.Recombination ? hooks.Recombination : kind == StateRateKind.CollisionRate ? hooks.CollisionRate : hooks.Avalanche;
                if (kind == StateRateKind.CollisionRate && pr.ElectronTemperature == null)
                    throw new ModelException("element " + e.Id + ": a collisionRate rule needs ionization.electronTemperature on the element");
                if (kind == StateRateKind.Avalanche && pr.ElectronTemperature?.AvalancheHeatFraction > 0)
                    throw new ModelException("element " + e.Id + ": avalancheHeatFraction acts on the built-in avalanche; user avalanche rules choose their energy with energyFrom. Remove avalancheHeatFraction or the avalanche rule.");
                if (kind == StateRateKind.CollisionRate && pr.FrequencyResolved)
                    throw new ModelException("element " + e.Id + ": a collision rate that changes in time acts at the carrier: set ionization.frequencyResolved false");
                string builtIn = kind == StateRateKind.Recombination
                    ? "rho/tau_rec + beta rho^2 (tau_rec = " + pr.RecombinationTimeS.ToString("R", CultureInfo.InvariantCulture) + " s, beta = " + pr.RecombinationBetaM3PerS.ToString("R", CultureInfo.InvariantCulture) + " m^3/s)"
                    : kind == StateRateKind.CollisionRate ? "1 / tau_c (tau_c = " + pr.CollisionTimeS.ToString("R", CultureInfo.InvariantCulture) + " s)"
                    : pr.Avalanche ? "sigma I / U rho (Drude)" : "none (ionization.avalanche false)";
                foreach (var r in ordered)
                {
                    var rule = StateRateRule.Create(r, kind, pr, c.Reg, Fingerprint);
                    list.Add(rule);
                    WarnModifier(c, r, "element " + e.Id, rule.Description);
                }
                var pe = c.Out.Provenance.Record("element:" + e.Id, props[0], string.Join("; ", list.Select(x => x.Description)), ordered.Max(r => r.Source), string.Join("; ", ordered.Select(r => r.Origin)));
                pe.Shadowed.Add("built-in: " + builtIn);
                ce.Notes.Add(props[0] + ": " + hooks.DeviceReason);
                if (hooks.ReadsSignals != null && pr.Signals == null) pr.Signals = hooks.ReadsSignals;
            }
        }

        /// <summary>The rules on property "plasmaIndex" that address element <paramref name="e"/> (by id or type), its material or global, as the
        /// density-to-index map of the plasma <paramref name="pr"/> (Physics/UserPlasmaIndex.cs): the winning replace rule (highest source, the later
        /// one on a tie), then the add and transform rules in order. Each rule warns once ("User override active") and is recorded in the
        /// provenance; notes say that the user map acts at the carrier only and that the CPU runs the element.</summary>
        private static void ApplyPlasmaIndexRules(Ctx c, SystemElement e, Material m, PlasmaResponse pr, CompiledElement ce)
        {
            var states = pr.Populations.SelectMany(p => p.Model.StateNames).ToList();
            const string prop = "plasmaIndex";
            var mine = c.Ov.Rules.Where(r => !r.IsLayerRule && string.Equals(r.Property, prop, StringComparison.OrdinalIgnoreCase)
                && (r.Matches("element", e.Id, e.Type) || r.Matches("material", m.Name, null) || r.Matches("global", null, null))).ToList();
            if (mine.Count == 0) return;
            string Fingerprint(string name)
            {
                var spec = (c.Run.Signals ?? new List<SignalSpec>()).LastOrDefault(x => x.Name == name) ?? c.Sys.Signals.LastOrDefault(x => x.Name == name);
                return spec != null ? spec.Fingerprint() : name;
            }
            OverrideRule rep = null;
            foreach (var r in mine) if (r.Mode == OverrideMode.Replace && (rep == null || r.Source >= rep.Source)) rep = r;
            var ordered = mine.Where(r => r.Mode != OverrideMode.Replace).OrderBy(r => r.Source).ThenBy(r => r.Order).ToList();
            if (rep != null) ordered.Insert(0, rep);
            foreach (var r in mine.Where(r => r.Mode == OverrideMode.Replace && r != rep))
            {
                c.Used.Add(r);
                c.Out.Warnings.Add(prop + " rule " + r.Target + " (" + r.Origin + ") on element " + e.Id + " is shadowed by the replace rule of " + rep.Origin + ".");
            }
            var hooks = pr.IndexHooks ?? (pr.IndexHooks = new PlasmaIndexHooks());
            foreach (var r in ordered)
            {
                var rule = PlasmaIndexRule.Create(r, c.Reg, Fingerprint, states, pr.ElectronTemperature != null);
                hooks.Rules.Add(rule);
                WarnModifier(c, r, "element " + e.Id, rule.Description);
            }
            var pe = c.Out.Provenance.Record("element:" + e.Id, prop, hooks.Description, ordered.Max(r => r.Source), string.Join("; ", ordered.Select(r => r.Origin)));
            pe.Shadowed.Add("built-in: Drude " + (pr.FrequencyResolved ? "at every frequency" : "at the carrier") + (pr.Absorption ? " with inverse bremsstrahlung" : " (absorption off)"));
            ce.Notes.Add(prop + ": the user index map acts at the carrier only (an instantaneous index in carrier-resolved mode); ionization.frequencyResolved applies to the built-in Drude part only"
                + (hooks.ReplacesBuiltIn ? ", which the replace rule removes" : ""));
            if (hooks.ReplacesBuiltIn && pr.Avalanche)
                ce.Notes.Add(prop + ": the replace rule removes the inverse-bremsstrahlung absorption that pays for the avalanche electrons; the absorption (dk) of the user map books the field's loss, and the run warns when the avalanche takes more energy than that dk absorbs");
            ce.Notes.Add(prop + ": " + hooks.DeviceReason);
            if (hooks.ReadsSignals != null && pr.Signals == null) pr.Signals = hooks.ReadsSignals;
        }

        /// <summary>The rules on property "population" that address element <paramref name="e"/> (by id or type), its material or global, as user
        /// populations (Physics/UserPopulation.cs) in the order of their source and position. Each rule warns once ("User override active") and is
        /// recorded in the provenance; notes say that the states run with RK4 on the CPU and reset at every pass. State names and labels must be
        /// unique within the element.</summary>
        private static List<PopulationResponse> CollectPopulations(Ctx c, SystemElement e, Material m, CompiledElement ce)
        {
            const string prop = "population";
            var mine = c.Ov.Rules.Where(r => !r.IsLayerRule && string.Equals(r.Property, prop, StringComparison.OrdinalIgnoreCase)
                && (r.Matches("element", e.Id, e.Type) || r.Matches("material", m.Name, null) || r.Matches("global", null, null))).OrderBy(r => r.Source).ThenBy(r => r.Order).ToList();
            var list = new List<PopulationResponse>();
            if (mine.Count == 0) return list;
            string Fingerprint(string name)
            {
                var spec = (c.Run.Signals ?? new List<SignalSpec>()).LastOrDefault(x => x.Name == name) ?? c.Sys.Signals.LastOrDefault(x => x.Name == name);
                return spec != null ? spec.Fingerprint() : name;
            }
            var stateNames = new HashSet<string>(StringComparer.Ordinal); var labels = new HashSet<string>(StringComparer.Ordinal);
            foreach (var r in mine)
            {
                var model = PopulationModel.Create(r, c.Reg, Fingerprint);
                if (!labels.Add(model.Label)) throw new ModelException(model.Origin + ": element " + e.Id + " already has a population labelled \"" + model.Label + "\"; give each population its own \"label\".");
                foreach (var sn in model.StateNames)
                    if (!stateNames.Add(sn)) throw new ModelException(model.Origin + ": state \"" + sn + "\" is already a state of another population of element " + e.Id + "; state names must be unique within an element.");
                var resp = new PopulationResponse(model, m.IndexAt(c.Omega0));
                list.Add(resp);
                WarnModifier(c, r, "element " + e.Id, model.Description);
                c.Out.Provenance.Record("element:" + e.Id, prop, model.Description, r.Source, r.Origin);
                ce.Notes.Add(prop + " " + model.Label + ": " + (model.IsCallback ? "the history callback computes the states (one call per evaluation; the element is not cached)" : "the states are integrated with classical RK4 (sub-steps with rate x step <= "
                    + RateSystem.MaxRateStep.ToString(CultureInfo.InvariantCulture) + ", the intensity interpolated linearly between samples)") + (model.Persist
                    ? " from initialM3 on the first pass and from the states the previous pass left, relaxed with the light off, on later passes; "
                    : " from initialM3 at the start of the time window at every pass; ") + resp.DeviceReason);
            }
            return list;
        }

        /// <summary>The engine's own value of a plasma input of a material (for add / transform on "ionization.KEY"): the material's data
        /// (catalogue) for a solid, NaN where there is none.</summary>
        private static double IonizationBase(Material m, string key)
        {
            if (m.IsGas) return double.NaN;
            var d = m.Ionization ?? SolidIonizationData.For(m.Name);
            if (d == null) return double.NaN;
            switch (key)
            {
                case "bandGapEv": return d.BandGapEv;
                case "effectiveMass": return d.EffectiveMass;
                case "neutralDensityM3": return d.NeutralDensityM3;
                case "collisionTimeS": return d.CollisionTimeS;
                case "recombinationTimeS": return d.RecombinationTimeS;
                default: return double.NaN;
            }
        }

        /// <summary>An integer property (a count, a photon number) must stay a whole number after add / transform rules.</summary>
        private static void CheckWhole(string property, double value, OverrideRule rule, string where)
        {
            if (!OverridableProperties.IsInteger(property)) return;
            if (double.IsNaN(value) || double.IsInfinity(value) || value != Math.Floor(value))
                throw new ModelException(rule.Origin + ": " + property + " of " + where + " is a whole number, but the " + OverrideRule.ModeName(rule.Mode) + " rule gives "
                    + value.ToString("R", CultureInfo.InvariantCulture) + ". Change the expression so that the result is an integer (round(...)).");
        }

        /// <summary>Overridable numbers of a nested object of an element ("ionization", "lidt"): the replace rules and the add / transform rules on
        /// the dotted names ("ionization.sigmaK") applied to a copy of <paramref name="obj"/>. A key the object does not hold takes
        /// <paramref name="baseOf"/> (the engine's own value, or NaN when it has none: add / transform then ask for the key to be written).</summary>
        private static JsonObject OverlayNested(Ctx c, SystemElement e, JsonObject obj, string prefix, Func<string, double> baseOf)
        {
            JsonObject copy = null;
            foreach (var key in OverridableProperties.KeysOf(prefix))
            {
                string prop = prefix + "." + key;
                var rep = Find(c, e, prop);
                var mods = c.Ov.FindModifiers("element", e.Id, e.Type, prop);
                if (rep == null && mods.Count == 0) continue;
                if (copy == null) { copy = new JsonObject(); if (obj != null) foreach (var kv in obj) copy.Set(kv.Key, kv.Value); }
                double v;
                if (rep != null) v = rep.RawValue.AsDouble();
                else if (copy.Has(key)) v = copy.GetDouble(key, double.NaN);
                else
                {
                    v = baseOf != null ? baseOf(key) : double.NaN;
                    if (double.IsNaN(v)) throw new ModelException(mods[0].Origin + ": mode " + OverrideRule.ModeName(mods[0].Mode) + " on " + prop + " of element " + e.Id + " needs a base value: the engine has none for it. Write \"" + key + "\" in the " + prefix + " object, or use mode replace.");
                }
                var src = rep?.Source ?? ModelSource.SystemData;
                if (mods.Count > 0)
                {
                    v = ScalarModifiers.Resolve(v, mods, c.Omega0, c.Reg, e.Id, out var how);
                    CheckWhole(prop, v, mods.Last(), "element " + e.Id);
                    foreach (var r in mods) WarnModifier(c, r, "element " + e.Id, prop + " = " + v.ToString("G6", CultureInfo.InvariantCulture) + " (" + how + ")");
                }
                else CheckWhole(prop, v, rep, "element " + e.Id);
                copy.Set(key, v);
            }
            return copy ?? obj;
        }

        /// <summary>A position-dependent field of an element (indexProfile, absorptionProfile, n2Scale, dopingProfile): the winning replace
        /// rule or the element's own key, then the add / transform rules on top; base <paramref name="neutral"/> when neither gives one.
        /// Null when there is nothing at all.</summary>
        private static ISpatialField ResolveField(Ctx c, SystemElement e, string key, double neutral, out ModelSource src, out string origin)
        {
            var spec = Model(c, e, key, out src);
            origin = spec?.Origin;
            var f = spec != null ? c.Reg.Create<ISpatialField>("field", spec) : null;
            if (f is FunctionField ff) ff.ElementId = e.Id;
            var rules = c.Ov.FindModifiers("element", e.Id, e.Type, key);
            if (rules.Count == 0) return f;
            f = ModifiedField.Create(f ?? new ConstantField(neutral), rules, c.Reg, e.Id);
            var top = rules.Last();
            if (spec == null || top.Source > src) src = top.Source;
            origin = string.Join("; ", new[] { origin }.Where(x => x != null).Concat(rules.Select(r => r.Origin)));
            foreach (var r in rules) WarnModifier(c, r, "element " + e.Id, f.Description);
            return f;
        }

        // ================================================================================== overrides helpers

        private static OverrideRule Find(Ctx c, SystemElement e, string property)
        {
            var r = c.Ov.FindReplace("element", e.Id, e.Type, property);
            if (r != null) c.Used.Add(r);
            return r;
        }

        private static double Num(Ctx c, SystemElement e, string property, double fallback, out ModelSource src)
        {
            var r = Find(c, e, property);
            double v;
            if (r != null) { src = r.Source; v = r.RawValue.AsDouble(); }
            else { src = e.Json.Has(property) ? ModelSource.SystemData : ModelSource.EngineDefault; v = e.Json.GetDouble(property, fallback); }
            return ResolveScalar(c, e, property, v, ref src, out _);   // add / transform rules (n2 only: OverrideRule.SupportedModes)
        }

        private static double Num(Ctx c, SystemElement e, string property, double fallback) => Num(c, e, property, fallback, out _);

        private static string Str(Ctx c, SystemElement e, string property, string fallback)
        {
            var r = Find(c, e, property);
            if (r != null) return r.RawValue.Kind == JsonKind.String ? r.RawValue.AsString() : r.RawValue.ToJson(false);
            return e.Json.GetString(property, fallback);
        }

        private static bool Bool(Ctx c, SystemElement e, string property, bool fallback)
        {
            var r = Find(c, e, property);
            if (r != null) return r.RawValue.AsBool();
            return e.Json.GetBool(property, fallback);
        }

        private static ModelSpec Model(Ctx c, SystemElement e, string property, out ModelSource source)
        {
            var r = Find(c, e, property);
            if (r != null) { source = r.Source; return r.Model; }
            source = ModelSource.SystemData;
            return e.Json.Has(property) ? ModelSpec.FromJson(e.Json[property], ModelSource.SystemData, "element " + e.Id + "." + property) : null;
        }

        private static Func<double, double> PerOmegaFunction(Ctx c, SystemElement e, string key, double scale, double fallback)
        {
            var pw = c.Sys.PerWavelength(e, key);
            if (pw == null) return _ => fallback;
            var (w, v) = pw.Value;
            if (w.Length == 1) { double x = v[0] * scale; return _ => x; }
            var o = Enumerable.Range(0, w.Length).OrderBy(i => w[i]).ToArray();
            var ws = o.Select(i => w[i]).ToArray(); var vs = o.Select(i => v[i] * scale).ToArray();
            var li = new LinearInterpolator(ws, vs);
            return x => x <= ws[0] ? vs[0] : x >= ws[ws.Length - 1] ? vs[vs.Length - 1] : li.Evaluate(x);
        }

        // ================================================================================== elements

        private static CompiledElement CompileElement(Ctx c, SystemElement e)
        {
            var ce = new CompiledElement { Source = e, Id = e.Id, Type = e.Type, Label = e.Label ?? e.Id };
            ce.Enabled = Bool(c, e, "enabled", true);
            ResolveProfileFile(e.Json["transverse"], c.Sys.BaseDirectory ?? c.Run.BaseDirectory);
            ResolveProfileFile(c.Run.Physics.Transverse, c.Run.BaseDirectory ?? c.Sys.BaseDirectory);
            ce.BeamIn = c.Track?.Clone();
            if (!ce.Enabled) { ce.Notes.Add("disabled"); ce.BeamOut = ce.BeamIn; return ce; }
            WarnUnreadSpatialProperties(c, e);
            string type = e.Type.ToLowerInvariant();
            switch (type)
            {
                case "dispersion": CompileDispersion(c, e, ce); break;
                case "bulk": case "gap": case "medium": CompileBulk(c, e, ce, type == "gap"); break;
                case "interface": case "surface": case "mirror": case "grating": CompileInterface(c, e, ce, type); break;
                case "gratingpair": CompileGratingPair(c, e, ce); break;
                case "chirpedmirror": CompileChirpedMirror(c, e, ce); break;
                case "aperture": CompileAperture(c, e, ce); break;
                case "mask": CompileMask(c, e, ce); break;
                case "modulator": CompileModulator(c, e, ce); break;
                case "bidirectional": CompileBidirectional(c, e, ce); break;
                case "prism": CompilePrism(c, e, ce); break;
                case "filter": case "custom":
                {
                    var spec = Model(c, e, e.Json.Has("filter") ? "filter" : "model", out var src) ?? throw new JsonException("needs a \"filter\" (or \"model\") spectral-filter model.");
                    var f = c.Reg.Create<ISpectralFilter>("filter", spec);
                    if (f is ExpressionFilter ef) ef.Omega0 = c.Omega0;
                    ce.Post.Add(new FilterTerm(f, type == "custom" ? "custom" : e.Json.GetString("mechanism", "filter")));
                    c.Out.Provenance.Record("element:" + e.Id, "filter", f.Description, src, spec.Origin);
                    break;
                }
                case "waveplate":
                {
                    if (CompileThickWaveplate(c, e, ce)) break;
                    double waves = e.Json.Has("retardanceWaves") ? Num(c, e, "retardanceWaves", 0.5) :
                        (e.Json.GetString("plate", "half").ToLowerInvariant().StartsWith("q") ? 0.25 : 0.5);
                    double lam = Num(c, e, "designWavelengthM", 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / c.Omega0);
                    double ang = Angle(c, e, "axis", 0);
                    ce.Post.Add(new WaveplateTerm(waves, 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / lam, ang));
                    break;
                }
                case "polarizer":
                {
                    // the glass of a real polariser (a Glan prism, a crystal or film polariser) adds its dispersion before the polarising action
                    double pth = Num(c, e, "thicknessM", 0);
                    if (e.Json.Has("material")) ce.InsideMaterial = GetMaterial(c, Str(c, e, "material", null));
                    if (e.Json.Has("material") && pth > 0)
                    {
                        var pm = GetMaterial(c, Str(c, e, "material", null));
                        ce.Pre.Add(new BulkTerm(pm, pth));
                    }
                    else if (e.Json.Has("material")) ce.Notes.Add("polarizer: a material without thicknessM adds no dispersion; give the glass path length in thicknessM");
                    ce.Post.Add(new PolarizerTerm(Angle(c, e, "axis", 0), Num(c, e, "extinctionRatio", 1e5), Num(c, e, "transmission", 1.0)));
                    break;
                }
                case "rotator":
                    ce.Post.Add(new RotatorTerm(Angle(c, e, "angle", 0)));
                    break;
                case "fiber": case "fibre": case "waveguide":
                    CompileFiber(c, e, ce);
                    break;
                case "plate": case "window": case "ndfilter":
                    CompilePlate(c, e, ce, type == "window" ? "plate" : type);
                    break;
                case "thinfilmpolarizer": case "tfp":
                    CompileTfp(c, e, ce);
                    break;
                case "faradayrotator": case "faraday":
                    CompileFaraday(c, e, ce);
                    break;
                case "wavefront": case "aberration":
                    CompileWavefront(c, e, ce);
                    break;
                case "probe": case "marker":
                    ce.Probe = true;
                    break;
                case "measuredfield":
                    CompileMeasuredField(c, e, ce);
                    break;
                case "lens":
                {
                    double f = Num(c, e, "focalLengthM", double.NaN);
                    var medium = GetMaterial(c, Str(c, e, "medium", "Air"));
                    Material lm = e.Json.Has("material") ? GetMaterial(c, Str(c, e, "material", null)) : null;
                    ce.InsideMaterial = lm;
                    double th = Num(c, e, "thicknessM", 0);
                    double fxl = Num(c, e, "focalLengthXM", f), fyl = Num(c, e, "focalLengthYM", f);
                    // a thick lens: the radii of its faces give the focal lengths (lensmaker equation with the thickness term)
                    var lensFaces = ReadFaces(c, e, false);
                    ce.FacesRead = lensFaces;
                    bool thick = lensFaces != null && lensFaces.Curved;
                    if (thick)
                    {
                        if (lm == null) throw new JsonException("element '" + e.Id + "': a lens with radii of curvature needs \"material\" (the glass the radii refer to) and \"thicknessM\".");
                        double n0 = lm.IndexAt(c.Omega0), nm0 = medium.IndexAt(c.Omega0);
                        var tx = Optics.FaceCurvature.ThickLens(n0, nm0, lensFaces.Front.RadiusXM, lensFaces.Back.RadiusXM, th);
                        var ty = Optics.FaceCurvature.ThickLens(n0, nm0, lensFaces.Front.RadiusYM, lensFaces.Back.RadiusYM, th);
                        void Check(double given, double got, string key)
                        {
                            if (!double.IsNaN(given) && Math.Abs(given - got) > 1e-6 * Math.Abs(got))
                                throw new JsonException(string.Format(CultureInfo.InvariantCulture,
                                    "element '{0}': \"{1}\" = {2:G8} m but the radii and thickness give an effective focal length of {3:G8} m at the carrier -- give the radii alone (\"{1}\" is then optional) or make them agree.", e.Id, key, given, got));
                        }
                        Check(Num(c, e, "focalLengthXM", f), tx.EffectiveFocalLengthM, e.Json.Has("focalLengthXM") ? "focalLengthXM" : "focalLengthM");
                        Check(Num(c, e, "focalLengthYM", f), ty.EffectiveFocalLengthM, e.Json.Has("focalLengthYM") ? "focalLengthYM" : "focalLengthM");
                        fxl = tx.EffectiveFocalLengthM; fyl = ty.EffectiveFocalLengthM;
                        ce.ReportedValues["lensEffectiveFocalLengthM"] = tx.EffectiveFocalLengthM;
                        ce.ReportedValues["lensBackFocalLengthM"] = tx.BackFocalLengthM;
                        ce.ReportedValues["lensFrontFocalLengthM"] = tx.FrontFocalLengthM;
                        ce.ReportedValues["lensPrincipalPlaneBackM"] = tx.BackPrincipalPlaneM;
                        ce.ReportedValues["lensPrincipalPlaneFrontM"] = tx.FrontPrincipalPlaneM;
                        if (!double.IsInfinity(fxl) && Math.Abs(fxl - fyl) > 1e-9 * Math.Abs(fxl)) ce.ReportedValues["lensEffectiveFocalLengthYM"] = ty.EffectiveFocalLengthM;
                        ce.Notes.Add(string.Format(CultureInfo.InvariantCulture, "thick lens: effective focal length {0:G8} m, back focal length {1:G8} m (principal planes {2:G5} / {3:G5} m inside the back / front vertex); a carried transverse profile gets the sag phase screens of the two faces with diffraction through the glass between them (the lens focuses the profile)", tx.EffectiveFocalLengthM, tx.BackFocalLengthM, tx.BackPrincipalPlaneM, tx.FrontPrincipalPlaneM));
                        // pulse-front delay at the tracked beam radius (Bor, Opt. Lett. 14, 119 (1989)): r^2 lambda (-dn/dlambda) / (2 c f (n - 1)), f (n - 1) from the radii;
                        // positive: the pulse front at r is ahead of the axis's (relative to the phase front). It uses the x radii of the faces (RadiusXM) and
                        // the geometric mean of the tracked beam's x and y radii, and the glass's own dispersion (a lens in vacuum or air)
                        double geom = 1 / ((double.IsInfinity(lensFaces.Front.RadiusXM) ? 0 : 1 / lensFaces.Front.RadiusXM) - (double.IsInfinity(lensFaces.Back.RadiusXM) ? 0 : 1 / lensFaces.Back.RadiusXM));
                        if (c.Track != null && !double.IsInfinity(geom))
                        {
                            double lam0 = 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / c.Omega0, dl = 1e-3 * lam0;
                            double nA = lm.IndexAt(2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / (lam0 - dl)), nB = lm.IndexAt(2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / (lam0 + dl));
                            double dndl = (nB - nA) / (2 * dl), rB = Math.Sqrt(c.Track.RadiusX * c.Track.RadiusY);
                            ce.ReportedValues["lensPulseFrontDelayAtBeamRadiusS"] = Transverse.FaceScreen.BorPulseFrontDelayS(rB, lam0, 2, dndl, geom);   // n - 1 = 1: f (n - 1) = geom
                        }
                    }
                    else if (double.IsNaN(f) || f == 0) throw new JsonException("lens needs a non-zero focalLengthM (or, with \"material\" and \"thicknessM\", the radiusOfCurvatureM of its faces).");
                    var lensAb = AberrationFrom(c, e, lm != null ? lm.IndexAt(c.Omega0) - medium.IndexAt(c.Omega0) : 0.5);
                    var lensEl = new Optics.SurfaceOpticsElement(thick ? "thick lens (sag screens of its faces)" : "thin lens", fxl, fyl, lm, medium, c.Omega0, lensAb);
                    if (thick) { lensEl.ThickFaces = lensFaces; lensEl.ThicknessM = th; }
                    ce.Active = lensEl;
                    if (lm != null && th > 0) ce.Pre.Add(new BulkTerm(lm, th));
                    else if (lm != null) ce.Notes.Add("lens: the material sets the chromatic focal length only; give thicknessM (the glass on axis) for its dispersion (GDD, TOD)");
                    c.Out.Provenance.Record("element:" + e.Id, "lens", ce.Active.Description, ModelSource.SystemData, "system file");
                    break;
                }
                case "beamsplitter": case "polarizingsplitter": case "leakmirror": case "dichroic":
                    CompileSplitter(c, e, ce, type);
                    break;
                case "delay":
                {
                    double tau = e.Json.Has("delayS") ? Num(c, e, "delayS", 0) : Num(c, e, "lengthM", 0) / PhysicalConstants.SpeedOfLightMPerS;
                    ce.Pre.Add(new DelayTerm(tau));
                    double tx = Num(c, e, "tiltXRad", 0), ty = Num(c, e, "tiltYRad", 0), ox = Num(c, e, "offsetXM", 0), oy = Num(c, e, "offsetYM", 0);
                    if (tx != 0 || ty != 0 || ox != 0 || oy != 0) ce.Active = new BeamTiltElement(tx, ty, ox, oy);
                    break;
                }
                case "user":
                {
                    var spec = Model(c, e, "callback", out var src) ?? throw new JsonException("user element needs \"callback\": \"@name\" (a registered element callback).");
                    string name = spec.Json.GetString("name") ?? throw new JsonException("user element: callback needs a name");
                    var cb = c.Reg.GetCallback<ElementCallback>(name, "element " + e.Id);
                    var prm = e.Json.GetObject("params");
                    ce.Active = new UserElement(name, cb, prm?.ToJson(false));
                    ce.LengthM = Num(c, e, "lengthM", 0);
                    c.Out.Provenance.Record("element:" + e.Id, "user", ce.Active.Description, src, spec.Origin);
                    break;
                }
                case "crystal":
                    Crystals.CrystalCompiler.Compile(Services(c), e, ce);
                    break;
                case "gain":
                    Gain.GainCompiler.Compile(Services(c), e, ce, false);
                    break;
                case "amplifier":
                    Gain.GainCompiler.Compile(Services(c), e, ce, true);
                    break;
                case "saturableabsorber": case "sesam":
                    Lasers.SaturableAbsorberElement.Compile(Services(c), e, ce);
                    break;
                case "oscillator":
                    Lasers.OscillatorCompiler.Compile(Services(c), e, ce);
                    break;
                case "resonator":
                    Lasers.ResonatorCompiler.Compile(Services(c), e, ce);
                    break;
                default:
                    if (Plugins.PluginManager.TryGetElementCompiler(e.Type, out var pc))
                    {
                        if (Plugins.PluginManager.ElementConflicts.TryGetValue(e.Type, out var clash) && !c.Out.Warnings.Contains(clash)) c.Out.Warnings.Add(clash);
                        pc(Services(c), e, ce); break;
                    }
                    if (string.Equals(e.Type, "transform", StringComparison.OrdinalIgnoreCase))
                        throw new JsonException("element '" + e.Id + "' is a \"transform\", which needs the fitting plugin; " + Plugins.PluginManager.MissingPluginHint("fitting") + ".");
                    throw new JsonException(UnknownElementMessage(e.Type, e.Id));
            }
            // end faces (flat, normal incidence): before the ghosts, which reflect from them
            if (FaceElementTypes.Contains(type)) AddFaceTerms(c, e, ce, type);
            if ((type == "bulk" || type == "medium" || type == "crystal" || type == "gain" || type == "amplifier" || type == "lens") && e.Json.Has("ghosts"))
                AddElementGhosts(c, e, ce, type == "medium" ? "bulk" : type);
            // additive filters on any element ("property": "filter", "mode": "add")
            foreach (var r in c.Ov.FindAdditive("element", e.Id, e.Type, "filter"))
            {
                c.Used.Add(r);
                var f = c.Reg.Create<ISpectralFilter>("filter", r.Model);
                if (f is ExpressionFilter ef) ef.Omega0 = c.Omega0;
                ce.Post.Add(new FilterTerm(f, "filter"));
                c.Out.Provenance.Record("element:" + e.Id, "filter (added)", f.Description, r.Source, r.Origin);
            }
            // nonlinear coating segments: the index in Pre of the term each runs before, counted over the terms that stay (losses off drops flat ones)
            foreach (var slot in ce.FaceSegments)
            {
                var terms = slot.InPost ? ce.Post : ce.Pre;
                int at = terms.IndexOf(slot.Anchor);
                if (at < 0) throw new InvalidOperationException("element '" + e.Id + "': the nonlinear coating's surface term is missing from the element's linear terms");
                at = c.Run.Physics.Losses ? at : terms.Take(at).Count(t => !(t.IsFlat && t.Mechanism != "dispersion"));
                if (slot.InPost) slot.AtPost = at; else slot.AtPre = at;
            }
            // scalar polarisation option collapses Jones terms
            if (string.Equals(c.Run.Physics.Polarization, "scalar", StringComparison.OrdinalIgnoreCase))
            {
                for (int i = 0; i < ce.Pre.Count; i++) if (ce.Pre[i] is JonesTerm) ce.Pre[i] = new ScalarizedTerm(ce.Pre[i]);
                for (int i = 0; i < ce.Post.Count; i++) if (ce.Post[i] is JonesTerm) ce.Post[i] = new ScalarizedTerm(ce.Post[i]);
            }
            if (!c.Run.Physics.Losses)
            {
                ce.Pre.RemoveAll(t => t.IsFlat && t.Mechanism != "dispersion");
                ce.Post.RemoveAll(t => t.IsFlat && t.Mechanism != "dispersion");
            }
            if (c.Track != null) TrackBeam(c, e, ce, type);
            ce.BeamOut = c.Track?.Clone();
            foreach (var a in ce.AfterTracking) a();
            return ce;
        }

        /// <summary>A relative initialProfile.file is relative to the file that names it.</summary>
        private static void ResolveProfileFile(JsonValue transverse, string dir)
        {
            if (transverse == null || transverse.Kind != JsonKind.Object || dir == null) return;
            var ip = transverse.AsObject().GetObject("initialProfile");
            string f = ip?.GetString("file", null);
            if (f != null && !System.IO.Path.IsPathRooted(f)) ip.Set("file", System.IO.Path.Combine(dir, f));
        }

        /// <summary>The tracked Gaussian beam at the entrance of the element being compiled, as a beam model for a
        /// medium of index n (null when tracking is off).</summary>
        private static IBeamModel TrackedBeam(Ctx c, double n) => c.Track?.ToModel(n);

        /// <summary>Index of a named material at the carrier, or 1 when it is unknown.</summary>
        private static double IndexOrOne(Ctx c, string name)
        {
            if (string.IsNullOrEmpty(name)) return 1.0;
            try { double n = GetMaterial(c, name).IndexAt(c.Omega0); return n > 0 && !double.IsNaN(n) ? n : 1.0; } catch { return 1.0; }
        }

        /// <summary>n(ω) of a named material, or null when unknown (the surface then does not disperse).</summary>
        private static Func<double, double> IndexOf(Ctx c, string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            try { var m = GetMaterial(c, name); return w => m.IndexAt(w); } catch { return null; }
        }

        private static void AddProfileDispersion(CompiledElement ce, bool tx, double magnification, Func<double, double> q)
        {
            if (ce.Active != null) { ce.Notes.Add("physics.spatioTemporal = profile: this surface already acts on the profile; its angular dispersion is tracked only"); return; }
            ce.Active = new Optics.DispersiveSurfaceElement { TiltWavenumber = q, Magnification = magnification, TangentialIsX = tx };
        }

        /// <summary>The dispersion an element adds from the spatio-temporal couplings of the beam (docs/reference/components.md#spatio-temporal-couplings):
        /// a polynomial phase term to fourth order, from the ray bundle of the tracked beam.</summary>
        private static void AddCouplingDispersion(Ctx c, CompiledElement ce, (double Gdd, double Tod, double Fod) d)
        {
            if (!c.StcPhase || double.IsNaN(d.Gdd) || (Math.Abs(d.Gdd) < 1e-36 && Math.Abs(d.Tod) < 1e-50)) return;   // below 1e-6 fs^2: round-off of the bundle
            ce.Post.Add(new PolynomialPhaseTerm(ce.Label + " (angular dispersion)", c.Omega0, 0, d.Gdd, d.Tod, d.Fod));
            ce.Notes.Add(string.Format(CultureInfo.InvariantCulture, "spatio-temporal coupling: {0:G4} fs^2, {1:G4} fs^3 of dispersion from the angular / spatial dispersion of the beam (the spectrum stays the field on each frequency's chief ray)", d.Gdd * 1e30, d.Tod * 1e45));
        }

        /// <summary>Advance the tracked Gaussian beam through one element (docs/reference/beam-tracking.md).</summary>
        private static void TrackBeam(Ctx c, SystemElement e, CompiledElement ce, string type)
        {
            // tilted faces (not a plate or prism, which track their own faces): refraction at the front face, the element, refraction at the back face
            bool faces = ce.Faces != null && (ce.Faces.Tilted || ce.Faces.Curved) && FaceElementTypes.Contains(type);
            if (faces)
            {
                TrackFace(c, ce, true);
                ce.BeamInside = c.Track.Clone();
                PatchBeamInside(ce);
            }
            TrackBeamCore(c, e, ce, type);
            if (faces)
            {
                ce.BeamAtBackVertex = c.Track.Clone();
                TrackFace(c, ce, false);
            }
            if (!c.StcTrack) c.Track.ClearCouplings();
            else AddCouplingDispersion(c, ce, c.Track.TakePendingDispersion());
        }

        /// <summary>The element's beam models were built from the tracked beam at the entrance (before the front face); with a tilted or curved
        /// front face they start from the beam behind it (Optics/FaceCurvature.cs; docs/reference/components.md#curved-faces).</summary>
        private static void PatchBeamInside(CompiledElement ce)
        {
            if (ce.Nonlinear != null && ce.Nonlinear.BeamFromTracking)
                ce.Nonlinear = ce.Nonlinear.WithBeam(ce.BeamInside.ToModel(ce.Nonlinear.TrackedIndex));
            else if (ce.Active is Transverse.SpatialBulkElement sb && sb.BeamFromTracking)
                sb.Beam = ce.BeamInside.ToModel(sb.TrackedIndex);
            else if (ce.Active is Crystals.CrystalElement xe && xe.BeamFromTracking)
            {
                xe.Beam = ce.BeamInside.ToModel(xe.TrackedIndex);
                ce.Notes.Add("beam: the tracked Gaussian beam behind the tilted or curved front face (" + xe.Beam.Description + ")");
            }
        }

        /// <summary>
        /// Curved faces and the transverse field (docs/reference/components.md#curved-faces): a spatial bulk element with faces at normal
        /// incidence takes them as sag phase screens (Transverse/FaceScreen.cs); a 1-D element leaves a carried profile to be rescaled at the
        /// next spatial element from the tracked beam, which includes the faces (a note says so); the spatial grid of a crystal or gain
        /// element, and tilted curved faces on a spatial bulk element, do not apply the sag (a warning says so).
        /// </summary>
        private static void AttachCurvedFaces(Ctx c, SystemElement e, CompiledElement ce, Optics.FaceSet fs)
        {
            if (!fs.Curved || ce.Active is Optics.SurfaceOpticsElement) return;
            if (ce.Active is Transverse.SpatialBulkElement sb && !fs.Tilted)
            {
                sb.Faces = fs;
                ce.Notes.Add("faces: the curved faces act on the spatial grid as sag phase screens (front face on a carried profile, back face on the field leaving)");
                return;
            }
            bool spatialHere = ce.Active is Transverse.SpatialBulkElement || (ce.Active is IActiveElement ae && ae.TransverseAware);
            bool spatialAnywhere = spatialHere || (c.Run.Physics.Transverse != null && Transverse.TransverseSpec.FromJson(c.Run.Physics.Transverse).IsSpatial)
                || c.Sys.Elements.Any(x => x.Json.Has("transverse") && Transverse.TransverseSpec.FromJson(x.Json["transverse"]).IsSpatial);
            if (!spatialAnywhere) return;
            if (spatialHere)
            {
                string msg = "Element '" + e.Id + "': its curved faces focus the tracked Gaussian beam only; the element's spatial grid does not apply their sag ("
                    + (fs.Tilted ? "tilted curved faces are not taken as phase screens" : "only bulk elements, lenses and mirrors take the faces' sag on a spatial grid")
                    + ") -- where the field must be focused on the grid, use a lens or curved mirror element, or untilted faces on a bulk element.";
                if (!c.Out.Warnings.Contains(msg)) c.Out.Warnings.Add(msg);
                ce.Notes.Add("faces: curved faces act on the tracked beam only; the spatial grid is not focused by them");
            }
            else ce.Notes.Add("faces: a carried transverse profile is rescaled at the next spatial element from the tracked beam, which includes the curved faces");
        }

        private static void TrackBeamCore(Ctx c, SystemElement e, CompiledElement ce, string type)
        {
            var t = c.Track;
            switch (type)
            {
                case "bulk": case "gap": case "medium":
                {
                    string mat = Find(c, e, "material")?.RawValue?.AsString() ?? e.Json.GetString("material", type == "gap" ? "Air" : null);
                    t.Propagate(ce.LengthM, IndexOrOne(c, mat), IndexOf(c, mat));
                    break;
                }
                case "lens":
                {
                    double f = Num(c, e, "focalLengthM", double.NaN);
                    double fx = Num(c, e, "focalLengthXM", f), fy = Num(c, e, "focalLengthYM", f);
                    if (ce.Faces != null && ce.Faces.Curved)
                    {
                        // thick lens: the curved faces act in TrackFace; between them the beam crosses the glass
                        string glass = Str(c, e, "material", null);
                        t.Propagate(Num(c, e, "thicknessM", 0), IndexOrOne(c, glass), IndexOf(c, glass));
                    }
                    else t.LensInMedium(fx, fy, IndexOrOne(c, Str(c, e, "medium", "Air")));
                    break;
                }
                case "interface": case "surface": case "mirror": case "grating":
                {
                    string mode = Str(c, e, "mode", type == "mirror" ? "reflect" : type == "grating" ? "diffract" : "refract").ToLowerInvariant();
                    double n1 = IndexOrOne(c, Str(c, e, "before", "Air"));
                    double aoiSigned = Num(c, e, "aoiDeg", double.NaN) * Math.PI / 180;
                    if (double.IsNaN(aoiSigned)) aoiSigned = Num(c, e, "aoiRad", 0);
                    if (e.Json.Has("aoiRad") && e.Json["aoiRad"].Kind == JsonKind.Array) aoiSigned = e.Json.GetDoubleArray("aoiRad").Average();
                    if (e.Json.Has("aoiDeg") && e.Json["aoiDeg"].Kind == JsonKind.Array) aoiSigned = e.Json.GetDoubleArray("aoiDeg").Average() * Math.PI / 180;
                    double aoi = Math.Abs(aoiSigned);
                    bool tx = Optics.BeamState.TangentialIsX(Angle(c, e, "planeOfIncidence", Math.PI / 2), out bool snapped);
                    if (snapped && aoi > 1e-6) ce.Notes.Add("beam tracking: the plane of incidence is not along x or y; astigmatism is applied about the nearer axis (" + (tx ? "x" : "y") + ")");
                    double roc = Num(c, e, "radiusOfCurvatureM", double.NaN);
                    double fl = Num(c, e, "focalLengthM", double.NaN);
                    if (mode == "reflect")
                    {
                        if (!double.IsNaN(roc) || !double.IsNaN(fl))
                        {
                            double R = !double.IsNaN(roc) ? roc : 2 * fl;
                            var (ft, fs) = Optics.BeamState.MirrorFocalLengths(R, aoi);
                            t.LensInMedium(tx ? ft : fs, tx ? fs : ft, n1);
                            if (aoi > 1e-3) ce.Notes.Add(string.Format(CultureInfo.InvariantCulture, "off-axis mirror: f_t = {0:G5} m (tangential, {2}), f_s = {1:G5} m (sagittal)", ft, fs, tx ? "x" : "y"));
                        }
                    }
                    else if (mode == "diffract" && (e.Json.Has("linesPerMm") || e.Json.Has("linesPerM") || Find(c, e, "linesPerMm") != null))
                    {
                        double lpm = e.Json.Has("linesPerM") && !e.Json.Has("linesPerMm") ? Num(c, e, "linesPerM", 0) : Num(c, e, "linesPerMm", 0) * 1e3;
                        int order = (int)Num(c, e, "order", -1);
                        double thOut = t.Grating(aoiSigned, 1 / lpm, order, tx);
                        if (c.StcProfile && !double.IsNaN(thOut))
                        {
                            double si = Math.Sin(aoiSigned), cc = PhysicalConstants.SpeedOfLightMPerS;
                            AddProfileDispersion(ce, tx, Math.Cos(thOut) / Math.Cos(aoiSigned), w => w / cc * Math.Sin(Math.Asin(Math.Max(-1, Math.Min(1, si + order * 2 * Math.PI * cc / w * lpm))) - thOut));
                        }
                        if (double.IsNaN(thOut)) ce.Notes.Add("beam tracking: diffraction order " + order + " is evanescent at the carrier -- the tracked beam is not diffracted");
                        else
                        {
                            ce.Notes.Add(string.Format(CultureInfo.InvariantCulture, "grating: order {0} leaves at {1:F3} deg (incidence {2:F3} deg, unfolded and signed), angular dispersion {3:G4} urad/nm", order, thOut * 180 / Math.PI, aoiSigned * 180 / Math.PI,
                                order * lpm / Math.Cos(thOut) * 1e-3));   // d theta / d lambda = m / (period cos theta_out), rad/m -> urad/nm
                        }
                    }
                    else
                    {
                        double n2 = IndexOrOne(c, Str(c, e, "after", mode == "refract" ? "Air" : Str(c, e, "before", "Air")));
                        if (mode == "refract" && Math.Abs(n2 - n1) > 1e-12)
                        {
                            var nBefore = IndexOf(c, Str(c, e, "before", "Air")); var nAfter = IndexOf(c, Str(c, e, "after", "Air"));
                            t.TiltedInterface(n1, n2, aoiSigned, tx, nBefore, nAfter);
                            if (c.StcProfile && nBefore != null && nAfter != null)
                            {
                                double th2 = Math.Asin(n1 * Math.Sin(aoiSigned) / n2), si = Math.Sin(aoiSigned);
                                AddProfileDispersion(ce, tx, Math.Cos(th2) / Math.Cos(aoiSigned), w => w / PhysicalConstants.SpeedOfLightMPerS * nAfter(w) * Math.Sin(Math.Asin(nBefore(w) * si / nAfter(w)) - th2));
                            }
                        }
                        if (!double.IsNaN(fl)) t.LensInMedium(fl, fl, mode == "refract" ? n2 : n1);
                        else if (!double.IsNaN(roc) && mode == "refract") { double P = (n2 - n1) / roc; t.Apply(1, 0, -P, 1, 1, 0, -P, 1); }
                    }
                    break;
                }
                case "gratingpair":
                {
                    t.Propagate(ce.LengthM, 1.0);
                    // single pass: the output carries the pair's spatial dispersion G cos(alpha) / cos^2(beta) d beta / d omega
                    if ((int)Num(c, e, "passes", 2) == 1)
                    {
                        double lpm = e.Json.Has("linesPerMm") ? Num(c, e, "linesPerMm", 0) * 1e3 : Num(c, e, "linesPerM", double.NaN);
                        double al = Angle(c, e, "aoi", double.NaN), g = Num(c, e, "separationM", double.NaN);
                        int order = Math.Abs((int)Num(c, e, "order", -1));   // as GratingPairTerm: sin(beta) = |m| lambda / d - sin(alpha)
                        double sb = order * 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / c.Omega0 * lpm - Math.Sin(al);
                        if (Math.Abs(sb) < 1 && !double.IsNaN(g))
                        {
                            double cb = Math.Sqrt(1 - sb * sb);
                            double dbdw = -2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS * order * lpm / (c.Omega0 * c.Omega0 * cb);
                            double eel = g * Math.Cos(al) / (cb * cb) * dbdw;
                            bool tx = Optics.BeamState.TangentialIsX(Angle(c, e, "planeOfIncidence", Math.PI / 2), out _);
                            t.AddSpatialDispersion(eel, tx);
                            ce.Notes.Add(string.Format(CultureInfo.InvariantCulture, "single pass: spatial chirp {0:G4} mm/nm at the output", eel * (-c.Omega0 * c.Omega0 / (2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS)) * 1e3 * 1e-9));
                        }
                    }
                    break;
                }
                default:
                    if (ce.TrackDucts != null && ce.LengthM > 0)
                    {
                        double n = ce.TrackingIndex > 0 ? ce.TrackingIndex : 1.0;
                        for (int pass = 0; pass < ce.TrackPasses; pass++)
                        {
                            double z = 0;
                            foreach (var (z0, len, invF) in ce.TrackDucts.OrderBy(d => d.ZM))
                            {
                                double zs = Math.Max(z, Math.Min(ce.LengthM, z0));
                                t.Propagate(zs - z, n); z = zs;
                                double l = Math.Max(0, Math.Min(ce.LengthM - z, len));
                                if (l > 0) { t.Duct(l, n, invF / (n * l), invF / (n * l)); z += l; }
                            }
                            t.Propagate(ce.LengthM - z, n);
                            if (pass < ce.TrackPasses - 1 && ce.TrackPassGapM > 0) t.Propagate(ce.TrackPassGapM, 1.0);
                        }
                        break;
                    }
                    if (ce.TrackLenses != null && ce.LengthM > 0)
                    {
                        double n = ce.TrackingIndex > 0 ? ce.TrackingIndex : 1.0;
                        for (int pass = 0; pass < ce.TrackPasses; pass++)
                        {
                            double z = 0;
                            foreach (var (zl, invF) in ce.TrackLenses.OrderBy(l => l.ZM))
                            {
                                double zc = Math.Max(z, Math.Min(ce.LengthM, zl));
                                t.Propagate(zc - z, n); z = zc;
                                if (invF != 0) t.Lens(1 / invF, 1 / invF);
                            }
                            t.Propagate(ce.LengthM - z, n);
                            if (pass < ce.TrackPasses - 1 && ce.TrackPassGapM > 0) t.Propagate(ce.TrackPassGapM, 1.0);
                        }
                        break;
                    }
                    if (TrackComponent(c, e, ce, t, type)) break;
                    if (ce.LengthM > 0)
                    {
                        bool known = ce.TrackingIndex > 0;
                        t.Propagate(ce.LengthM, known ? ce.TrackingIndex : 1.0);
                        if (!known) ce.Notes.Add("beam tracking: element treated as " + ce.LengthM.ToString("G4", CultureInfo.InvariantCulture) + " m of free space");
                    }
                    break;
            }
        }

        private static double Angle(Ctx c, SystemElement e, string baseName, double fallbackRad)
        {
            if (Find(c, e, baseName + "Deg") != null || e.Json.Has(baseName + "Deg")) return Num(c, e, baseName + "Deg", 0) * Math.PI / 180;
            return Num(c, e, baseName + "Rad", fallbackRad);
        }

        /// <summary>measuredField: the beam replaced by a measured spectrum, a phase and an energy (MeasuredField.cs; docs/reference/measured-data.md#measured-field-element).</summary>
        private static void CompileMeasuredField(Ctx c, SystemElement e, CompiledElement ce)
        {
            string origin = "element '" + e.Id + "'";
            double lref = Num(c, e, "referenceWavelengthM", double.NaN);
            var mf = MeasuredFieldElement.FromJson(e.Json.GetObject("spectrum"), Str(c, e, "phase", null), e.Json.GetObject("chirp"), e.Json.GetObject("phaseData"),
                e.Json.Has("polarization") ? e.Json["polarization"] : null, Num(c, e, "energyJ", double.NaN),
                double.IsNaN(lref) ? double.NaN : 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / lref, Num(c, e, "delayS", 0),
                c.Sys.BaseDirectory ?? c.Run.BaseDirectory, origin);
            var prep = mf.Spectrum?.Prepared();
            if (prep != null) { ce.Notes.AddRange(prep.Notes.Select(n => origin + ": " + n)); c.Out.Warnings.AddRange(prep.Warnings.Select(w => origin + ": " + w)); }
            if (mf.Spectrum != null && mf.PhaseMode != "file" && prep?.PhaseRad != null)
                ce.Notes.Add("measuredField: the spectrum's phase column is not used (phase \"" + mf.PhaseMode + "\")");
            ce.ProgrammedGddS2 = Math.Abs(mf.ChirpGddS2);
            if (mf.DelayS != 0) ce.SatelliteDelayS = Math.Abs(mf.DelayS);   // room in the window for the shifted pulse
            ce.Active = mf;
            c.Out.Provenance.Record("element:" + e.Id, "measuredField", mf.Description, ModelSource.SystemData, "system file");
        }

        private static void CompileDispersion(Ctx c, SystemElement e, CompiledElement ce)
        {
            ce.LengthM = Num(c, e, "lengthM", 0);
            var gd = c.Sys.PerWavelength(e, "groupDelayS");
            if (gd != null)
            {
                var gy = c.Sys.PerWavelength(e, "groupDelayYS");
                var t = new SampledGroupDelayTerm(ce.Label, gd.Value.Omega, gd.Value.Values, gy?.Values);
                ce.Pre.Add(t);
                c.Out.Provenance.Record("element:" + e.Id, "dispersion", t.Description, ModelSource.SystemData, "system file");
            }
            else if (e.Json.Has("gddS2") || e.Json.Has("todS3") || e.Json.Has("fodS4") || e.Json.Has("groupDelayAtCarrierS") || e.Json.Has("gddFs2") || e.Json.Has("todFs3") || e.Json.Has("fodFs4"))
            {
                double wr = e.Json.Has("referenceWavelengthM") ? 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / e.Json.GetDouble("referenceWavelengthM", 0) : c.Omega0;
                var t = new PolynomialPhaseTerm(ce.Label, wr, Num(c, e, "groupDelayAtCarrierS", 0),
                    Num(c, e, "gddS2", 0) + Num(c, e, "gddFs2", 0) * 1e-30, Num(c, e, "todS3", 0) + Num(c, e, "todFs3", 0) * 1e-45, Num(c, e, "fodS4", 0) + Num(c, e, "fodFs4", 0) * 1e-60);
                ce.Pre.Add(t);
                c.Out.Provenance.Record("element:" + e.Id, "dispersion", t.Description, ModelSource.SystemData, "system file");
            }
            else if (c.Sys.PerWavelength(e, "phaseRad") != null)
            {
                var ph = c.Sys.PerWavelength(e, "phaseRad").Value;
                var wl = ph.Omega.Select(w => 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / w).ToArray();
                var spec = new ModelSpec("table", new JsonObject().Set("kind", "table").Set("wavelengthsM", JsonValue.FromArray(wl)).Set("phaseRad", JsonValue.FromArray(ph.Values)).Set("outside", "hold"), ModelSource.SystemData, "element " + e.Id);
                ce.Pre.Add(new FilterTerm(c.Reg.Create<ISpectralFilter>("filter", spec), "dispersion"));
            }
            var tr = c.Sys.PerWavelength(e, "transmission");
            if (tr != null)
                ce.Pre.Add(MakeLoss(tr.Value.Omega, tr.Value.Values, e.Json.GetString("lossMechanism", "transmission"), ce.Label + " transmission"));
            double air = Num(c, e, "airPathM", 0);
            if (air > 0 && c.AirReferenced && c.Run.Physics.AbsoluteIndex)
            {
                ce.Pre.Add(new AirExcessTerm(c.EnvAir, air));
                ce.Notes.Add("absolute index: added dispersion of " + air.ToString("G5", CultureInfo.InvariantCulture) + " m of air (data quoted relative to air)");
            }
        }

        /// <summary>n4, n6 and the saturation intensity of the built-in Kerr term: element &gt; override &gt; material, with the add / transform rules.
        /// The polynomial and the saturating law exclude each other; "replaceKerr": true switches both off with n2.</summary>
        private static void ApplyHigherOrderKerr(Ctx c, SystemElement e, Material m, NonlinearMedium med)
        {
            double Record(string key, double v, ModelSource src, double fromMaterial, string unit)
            {
                if (!double.IsNaN(v) && (v != 0 || fromMaterial != 0))
                    c.Out.Provenance.Record("element:" + e.Id, key, v.ToString("G4", CultureInfo.InvariantCulture) + " " + unit,
                        src == ModelSource.EngineDefault ? ModelSource.MaterialDefault : src, Find(c, e, key)?.Origin ?? (e.Json.Has(key) ? "element " + e.Id : "material " + m.Name));
                return v;
            }
            double n4 = Num(c, e, "n4M4PerW2", m.N4, out var n4Src), n6 = Num(c, e, "n6M6PerW3", m.N6, out var n6Src);
            double isat = Num(c, e, "kerrSaturationIntensityWPerM2", m.KerrSaturationIntensityWPerM2, out var satSrc);
            med.N4 = Record("n4M4PerW2", n4, n4Src, m.N4, "m^4/W^2");
            med.N6 = Record("n6M6PerW3", n6, n6Src, m.N6, "m^6/W^3");
            med.KerrSaturationIntensityWPerM2 = Record("kerrSaturationIntensityWPerM2", isat, satSrc, m.KerrSaturationIntensityWPerM2, "W/m^2");
            if (double.IsNaN(med.N4) || double.IsInfinity(med.N4) || double.IsNaN(med.N6) || double.IsInfinity(med.N6))
                throw new ModelException("element '" + e.Id + "': n4M4PerW2 and n6M6PerW3 must be finite numbers");
            bool given = e.Json.Has("kerrSaturationIntensityWPerM2") || Find(c, e, "kerrSaturationIntensityWPerM2") != null
                || c.Ov.FindModifiers("element", e.Id, e.Type, "kerrSaturationIntensityWPerM2").Count > 0;
            double sat = med.KerrSaturationIntensityWPerM2;
            if ((given && double.IsNaN(sat)) || (!double.IsNaN(sat) && !(sat > 0) ) || double.IsInfinity(sat))
                throw new ModelException("element '" + e.Id + "': kerrSaturationIntensityWPerM2 must be a positive number of W/m^2 (got " + sat.ToString("G4", CultureInfo.InvariantCulture) + "); leave the key out for no saturation");
            if (med.HasKerrSaturation && (med.N4 != 0 || med.N6 != 0))
                throw new ModelException("element '" + e.Id + "': both a polynomial Kerr law (n4M4PerW2 " + med.N4.ToString("G4", CultureInfo.InvariantCulture) + ", n6M6PerW3 " + med.N6.ToString("G4", CultureInfo.InvariantCulture)
                    + ") and a saturating one (kerrSaturationIntensityWPerM2 " + sat.ToString("G4", CultureInfo.InvariantCulture) + "); choose one law (set the other's keys to 0 or leave them out)");
        }

        /// <summary>The n2 spectrum (element &gt; override &gt; material): only its shape is used, as the ratio to the value at the element's carrier,
        /// where n2 is the element's resolved value. A table in m^2/W that differs from it there by more than 1e-3 gives a warning.</summary>
        private static void ApplyKerrSpectrum(Ctx c, SystemElement e, Material m, NonlinearMedium med)
        {
            var spec = Model(c, e, "n2Spectrum", out var src);
            IKerrSpectrum s = spec != null ? c.Reg.Create<IKerrSpectrum>("n2Spectrum", spec) : m.N2Spectrum;
            if (s == null) return;
            double w0 = c.Omega0, v0 = s.Value(w0);
            if (!(v0 > 0 || v0 < 0) || double.IsInfinity(v0))
                throw new ModelException("element '" + e.Id + "': n2Spectrum (" + s.Description + ") gives " + v0.ToString("G4", CultureInfo.InvariantCulture) + " at the carrier; it must be a finite non-zero number there, as the spectrum is used relative to it");
            if (med.HasKerrSaturation)
                throw new ModelException("element '" + e.Id + "': n2Spectrum does not combine with kerrSaturationIntensityWPerM2; remove one of them");
            med.KerrSpectrum = w => s.Value(w) / v0;
            if (s is TableKerrSpectrum table) { med.KerrSpectrumTableMin = table.OmegaMin; med.KerrSpectrumTableMax = table.OmegaMax; }
            c.Out.Provenance.Record("element:" + e.Id, "n2Spectrum", s.Description, spec != null ? src : ModelSource.MaterialDefault, spec != null ? spec.Origin : "material " + m.Name);
            if (s.IsAbsolute && Math.Abs(v0 - med.N2) > 1e-3 * Math.Abs(med.N2))
                c.Out.Warnings.Add(string.Format(CultureInfo.InvariantCulture, "Element '{0}': the n2Spectrum table gives {1:G4} m^2/W at the carrier but the element's n2 is {2:G4} m^2/W; the run uses n2 at the carrier and the table's shape. Set n2 to the table value to use the table's magnitude.", e.Id, v0, med.N2));
        }

        /// <summary>Notes on an n2 spectrum that the grid shows: frequencies where n2 changes sign (no chi(3) drive there) and a table that ends
        /// inside the input spectrum (down to 1e-4 of its peak).</summary>
        private static void ReportKerrSpectrumRange(Ctx c, CompiledElement ce, NonlinearMedium med)
        {
            var input = c.Out.Input; var w = input.Grid.OmegaAbsolute;
            if (w.Any(x => x > 0 && !(med.KerrSpectrum(x) > 0)))
                ce.Notes.Add("n2Spectrum: n2 changes sign inside the frequency grid; the chi(3) terms do not drive those frequencies");
            if (double.IsNaN(med.KerrSpectrumTableMin)) return;
            var p = input.SpectralIntensity();
            double peak = p.Max();
            if (Enumerable.Range(0, w.Length).Any(i => p[i] > 1e-4 * peak && (w[i] < med.KerrSpectrumTableMin || w[i] > med.KerrSpectrumTableMax)))
                ce.Notes.Add("n2Spectrum: the input spectrum reaches past the ends of the table; n2 is held constant there");
        }

        /// <summary>Lists, in the provenance and the run notes, the catalogue values of the material that a nonlinear element really used
        /// (a value the run spec or the system file overrides is not listed).</summary>
        private static void ReportNonlinearCatalogue(Ctx c, SystemElement e, Material m, NonlinearMedium med, bool n2Overridden, bool kerrOverridden, bool ramanOverridden)
        {
            var prov = c.Out.Provenance; string target = "element:" + e.Id;
            void U(string prop, string key) { if (m.Used.TryGetValue(key, out var q)) prov.UseCatalogue(target, prop, q, m.Name, c.Out.Notes); }
            if (!n2Overridden) U("n2", "n2");
            if (!kerrOverridden && med.KerrAnisotropy != 0) U("kerrAnisotropy", "kerrAnisotropy");
            if (!ramanOverridden && med.EffectiveRamanFraction > 0) { U("raman", "raman"); U("ramanFraction", "ramanFraction"); }
            if (med.Rotational != null && c.Run.Physics.Raman)
                foreach (var key in m.Used.Keys.Where(k => k.StartsWith("rotation:", StringComparison.Ordinal) || k.StartsWith("dephasing:", StringComparison.Ordinal) || k.StartsWith("vibration:", StringComparison.Ordinal)).ToList()) U(key.Replace(':', '.'), key);
        }

        /// <summary>The ionisation data (band gap or ionisation potential, ...) come from the catalogue unless the ionization block gives them itself.</summary>
        /// <summary>Fidelity quick: the spatial models can be replaced by the 1-D model only when every spatial element has a beam to take over
        /// (an element without one gets its transverse profile from the element before it).</summary>
        private static bool CanCollapseTransverse(Ctx c)
        {
            if (c.Track != null || c.Run.InputBeam != null || c.Sys.InputBeam != null) return true;
            foreach (var el in c.Sys.Elements)
            {
                bool spatial = el.Json.Has("transverse") ? Transverse.TransverseSpec.FromJson(el.Json["transverse"]).IsSpatial : c.Run.Physics.Transverse != null && Transverse.TransverseSpec.FromJson(c.Run.Physics.Transverse).IsSpatial;
                if (spatial && !el.Json.Has("beam") && Find(c, el, "beam") == null) return false;
            }
            return true;
        }

        private static void ReportIonizationCatalogue(Ctx c, SystemElement e, Material m, JsonObject spec)
        {
            var prov = c.Out.Provenance; string target = "element:" + e.Id;
            if (m.IsGas)
            {
                var used = m.GasMixture != null ? m.GasMixture.Select(x => x.Species) : string.Equals(m.GasSpecies, "Air", StringComparison.OrdinalIgnoreCase) ? GasData.AirComposition.Where(x => x.Species != "Ar").Select(x => x.Species) : new[] { m.GasSpecies };
                string model = spec?.GetString("model", "ppt") ?? "ppt", set = spec != null && spec.Has("moadkCoefficients") && spec["moadkCoefficients"].Kind == JsonKind.Array ? null : "moadk";
                foreach (var sp in used)
                {
                    var entry = GasData.Get(sp)?.Entry;
                    if (spec != null && spec.GetInt("stages", 1) > 1 && entry?.TryQ("ionizationStages") is CatalogueQuantity sq) prov.UseCatalogue(target, "ionizationStages", sq, sp, c.Out.Notes);
                    if (string.Equals(model, "moadk", StringComparison.OrdinalIgnoreCase) && set != null && entry?.TryQ("moadk") is CatalogueQuantity mq) prov.UseCatalogue(target, "moadk", mq, sp, c.Out.Notes);
                }
                if (spec != null && spec.Has("ionizationEv")) return;
                var species = m.GasMixture != null ? m.GasMixture.Select(x => x.Species) : string.Equals(m.GasSpecies, "Air", StringComparison.OrdinalIgnoreCase) ? GasData.AirComposition.Select(x => x.Species) : new[] { m.GasSpecies };
                foreach (var sp in species) { var q = GasData.Get(sp)?.Entry?.TryQ("ionization"); if (q != null) prov.UseCatalogue(target, "ionization", q, sp, c.Out.Notes); }
            }
            else if (m.Ionization == null)
            {
                // which of the five inputs the run gives itself; the rest come from the catalogue (or, for a material without data, from the generic defaults)
                var own = new[] { "bandGapEv", "effectiveMass", "neutralDensityM3", "collisionTimeS", "recombinationTimeS" }.Where(k => spec != null && spec.Has(k)).ToList();
                var q = SolidIonizationData.CatalogueQuantityOf(m.Name);
                string what = q != null ? "catalogue" : "generic default";
                if (q == null) q = SolidIonizationData.DefaultsQuantity;
                if (own.Count < 5 && (q != SolidIonizationData.DefaultsQuantity || own.Count > 0))
                {
                    if (own.Count > 0) c.Out.Notes.Add("ionization of '" + m.Name + "': the run gives " + string.Join(", ", own) + "; the other inputs are the " + what + " values (" + q.Path + ").");
                    prov.UseCatalogue(target, "ionization", q, m.Name, c.Out.Notes);
                }
            }
        }

        private static LinearTerm MakeLoss(double[] omega, double[] powerT, string mechanism, string description)
        {
            if (powerT.All(v => Math.Abs(v - powerT[0]) < 1e-12)) return new FlatLossTerm(powerT[0], mechanism, description);
            return new SampledLossTerm(omega, powerT, mechanism, description);
        }

        /// <summary>The THz split (rad/s) of a bulk element: a split index's crossover, else the element's thzSplitHz, else physics.thzSplitHz.</summary>
        private static double ThzSplitRad(Ctx c, SystemElement e, Material m)
        {
            if (m.Index is SplitIndex s) return s.CrossoverRad;
            double hz = e.Json.Has("thzSplitHz") ? e.Json.GetDouble("thzSplitHz", 0) : c.Run.Physics.ThzSplitHz;
            if (!(hz >= 0)) throw new ModelException("element '" + e.Id + "': thzSplitHz must be >= 0 (Hz).");
            return 2 * Math.PI * hz;
        }

        private static void CompileBulk(Ctx c, SystemElement e, CompiledElement ce, bool isGap)
        {
            var matOv = Find(c, e, "material");
            string matName = matOv != null ? matOv.RawValue.AsString() : e.Json.GetString("material", isGap ? "Air" : null);
            if (string.IsNullOrEmpty(matName)) throw new JsonException("bulk element needs a \"material\".");
            var m = GetMaterial(c, matName);
            Material envGas = null;
            if (string.Equals(MaterialLibrary.Canonical(matName), "Air", StringComparison.OrdinalIgnoreCase) && (isGap || c.EnvSet != null))
            {
                envGas = EnvironmentGasFor(c, e, isGap, out var gst);
                if (envGas != null) { m = envGas; ce.Notes.Add("gas of this element (environment): " + gst.Describe()); }
            }
            if (envGas == null && isGap && e.Json.Has("air") && e.Json["air"].Kind == JsonKind.Object && string.Equals(MaterialLibrary.Canonical(matName), "Air", StringComparison.OrdinalIgnoreCase))
            {
                m = GapAir(c, e);
                ce.Notes.Add("air of this gap: " + m.Index.Description);
            }
            ce.LengthM = Num(c, e, "lengthM", double.NaN, out var lenSrc);
            if (double.IsNaN(ce.LengthM) || ce.LengthM < 0) throw new JsonException("needs a non-negative \"lengthM\".");
            var tvi = BindElementMaterial(c, e, ce, ref m);
            ce.ThzMaterial = m;
            ce.InsideMaterial = m;

            var background = new List<LinearTerm>();
            var gd = c.Sys.PerWavelength(e, "groupDelayS");
            string dispSource = Str(c, e, "dispersionSource", "auto").ToLowerInvariant();
            var idxSrc = m.Provenance.TryGetValue("index", out var ip) ? ip.Source : ModelSource.MaterialDefault;
            bool useSampled = gd != null && dispSource != "material" && (dispSource == "data" || idxSrc < ModelSource.SystemOverride);
            if (useSampled)
            {
                var gy = c.Sys.PerWavelength(e, "groupDelayYS");
                var t = new SampledGroupDelayTerm(ce.Label, gd.Value.Omega, gd.Value.Values, gy?.Values);
                background.Add(t);
                c.Out.Provenance.Record("element:" + e.Id, "dispersion", t.Description, ModelSource.SystemData, "system file (traced)");
                if (c.AirReferenced && c.Run.Physics.AbsoluteIndex && m.IsGas && string.Equals(MaterialLibrary.Canonical(matName), "Air", StringComparison.OrdinalIgnoreCase))
                    background.Add(new AirExcessTerm(envGas ?? c.EnvAir, ce.LengthM));
            }
            else
            {
                var t = new BulkTerm(m, ce.LengthM);
                background.Add(t);
                c.Out.Provenance.Record("element:" + e.Id, "dispersion", "material " + m.Name + " (" + m.Index.Description + "), L = " + ce.LengthM.ToString("G6", CultureInfo.InvariantCulture) + " m",
                    gd != null ? idxSrc : ModelSource.MaterialDefault, gd != null ? "material index overridden -> traced data ignored" : "material");
                if (m.Used.TryGetValue("index", out var indexQ)) c.Out.Provenance.UseCatalogue("element:" + e.Id, "index", indexQ, m.Name, c.Out.Notes);
            }
            double tiltDeg = Num(c, e, "pulseFrontTiltDeg", 0);
            if (!(tiltDeg >= 0 && tiltDeg < 89)) throw new ModelException("element '" + e.Id + "': pulseFrontTiltDeg must lie between 0 and 89 degrees.");
            double tiltSplit = ThzSplitRad(c, e, m);
            if (tiltDeg > 0)
            {
                if (tiltSplit <= 0) tiltSplit = 0.5 * c.Omega0;
                var tilt = new TiltedPulseFrontTerm(m, ce.LengthM, tiltDeg * Math.PI / 180, c.Omega0, tiltSplit);
                background.Add(tilt);
                c.Out.Provenance.Record("element:" + e.Id, "pulseFrontTiltDeg", tilt.Description + "; lengthM is along the THz direction", ModelSource.SystemData, "system file");
            }
            var tr = c.Sys.PerWavelength(e, "transmission");
            if (tr != null) background.Add(MakeLoss(tr.Value.Omega, tr.Value.Values, "absorption", ce.Label + " internal transmission"));
            else if (m.Attenuation != null) background.Add(new AttenuationTerm(m.Attenuation, ce.LengthM, m.Name));

            // ---- nonlinear medium
            var med = new NonlinearMedium
            {
                N2 = m.N2, RamanFraction = m.RamanFraction, Raman = m.Raman,
                EnableRaman = c.Run.Physics.Raman, EnableSelfSteepening = c.Run.Physics.SelfSteepening
            };
            if (c.Run.Physics.Raman && m.Rotational != null)
            {
                med.Rotational = m.Rotational;
                c.Out.Provenance.Record("element:" + e.Id, "rotationalRaman", m.Rotational.Description + string.Format(CultureInfo.InvariantCulture, "; adiabatic n2 {0:G3} m^2/W", m.Rotational.AdiabaticN2), ModelSource.MaterialDefault, "material " + m.Name);
            }
            var n2r = Find(c, e, "n2");
            bool n2InElement = n2r == null && e.Json.Has("n2");   // the element's own n2 (documented: overrides the material's)
            if (n2r != null) med.N2 = n2r.RawValue.AsDouble();
            else if (n2InElement) med.N2 = e.Json.GetDouble("n2", med.N2);
            var n2Src = n2r?.Source ?? (n2InElement ? ModelSource.SystemData : (m.Provenance.TryGetValue("n2", out var np) ? np.Source : ModelSource.MaterialDefault));
            // element add / transform rules, at this element's carrier; a fibre's own material already has them (CompilerFiber reads n2 with Num)
            string n2How = null;
            bool fibreN2 = n2r == null && m.Name != null && m.Name.StartsWith("fiber:", StringComparison.Ordinal);
            if (!fibreN2) med.N2 = ResolveScalar(c, e, "n2", med.N2, ref n2Src, out n2How);
            c.Out.Provenance.Record("element:" + e.Id, "n2", med.N2.ToString("G4", CultureInfo.InvariantCulture) + " m^2/W" + (n2How != null ? " (" + n2How + ")" : ""), n2Src, n2r?.Origin ?? (n2InElement ? "element " + e.Id : "material " + m.Name));
            ApplyHigherOrderKerr(c, e, m, med);
            ApplyKerrSpectrum(c, e, m, med);
            // cubic anisotropy of the electronic Kerr response: element > override > material; orientation from the element
            var kar = Find(c, e, "kerrAnisotropy");
            med.KerrAnisotropy = kar != null ? kar.RawValue.AsDouble() : e.Json.Has("kerrAnisotropy") ? e.Json.GetDouble("kerrAnisotropy", 0) : m.KerrAnisotropy;
            { var karSrc = ModelSource.SystemData; med.KerrAnisotropy = ResolveScalar(c, e, "kerrAnisotropy", med.KerrAnisotropy, ref karSrc, out _); }   // add / transform rules
            if (med.KerrAnisotropy != 0)
            {
                med.CubicAxes = CubicAxesInLab(e.Json.GetDoubleArray("kerrCutAxis"), Num(c, e, "kerrAzimuthDeg", 0), e.Id);
                c.Out.Provenance.Record("element:" + e.Id, "kerrAnisotropy", string.Format(CultureInfo.InvariantCulture, "sigma = {0:G4}, cut {1}, azimuth {2:G4} deg", med.KerrAnisotropy,
                    e.Json.Has("kerrCutAxis") ? "[" + string.Join(" ", e.Json.GetDoubleArray("kerrCutAxis").Select(x => x.ToString("G4", CultureInfo.InvariantCulture))) + "]" : "[0 0 1]", Num(c, e, "kerrAzimuthDeg", 0)),
                    kar?.Source ?? (e.Json.Has("kerrAnisotropy") ? ModelSource.SystemData : ModelSource.MaterialDefault), kar?.Origin ?? (e.Json.Has("kerrAnisotropy") ? "element " + e.Id : "material " + m.Name));
            }
            var rr = Find(c, e, "raman");
            // the element's own "raman" model (an object or a catalogue / kind name) is read like an override; a run override wins
            if (rr == null && e.Json.TryGet("raman", out var ownRaman) && (ownRaman.Kind == JsonKind.Object || ownRaman.Kind == JsonKind.String) && !string.Equals(ownRaman.Kind == JsonKind.String ? ownRaman.AsString() : "", "none", StringComparison.OrdinalIgnoreCase))
            {
                var ownSpec = ownRaman.Kind == JsonKind.String
                    ? new ModelSpec(ownRaman.AsString(), new JsonObject().Set("kind", ownRaman.AsString()), ModelSource.SystemData, "element " + e.Id + ".raman")
                    : ModelSpec.FromJson(ownRaman, ModelSource.SystemData, "element " + e.Id + ".raman");
                rr = new OverrideRule { Target = "element:" + e.Id, Property = "raman", Model = ownSpec, RawValue = ownRaman, Source = ModelSource.SystemData, Origin = "element " + e.Id };
            }
            if (rr != null && rr.RawValue.Kind == JsonKind.Bool && !rr.RawValue.AsBool()) med.Rotational = null;
            // the element's "raman": false (or "none") takes all of n2 as instantaneous: no delayed response, the rotational one included
            // (a run override of the element's raman wins)
            if (rr == null && e.Json.TryGet("raman", out var rawRaman) && ((rawRaman.Kind == JsonKind.Bool && !rawRaman.AsBool())
                || (rawRaman.Kind == JsonKind.String && string.Equals(rawRaman.AsString(), "none", StringComparison.OrdinalIgnoreCase))))
            { med.Rotational = null; med.Raman = null; med.RamanFraction = 0; }
            if (rr != null && rr.RawValue.Kind == JsonKind.Bool && rr.RawValue.AsBool()) rr = null;   // "value": true keeps the material's Raman response
            if (rr != null && rr.Model == null) { med.Raman = null; med.RamanFraction = 0; }   // "value": false
            else if (rr != null)
            {
                med.Raman = c.Reg.Create<IDelayedResponse>("delayedResponse", rr.Model);
                med.RamanFraction = rr.Model.Json.GetDouble("fR", !double.IsNaN(MaterialLibrary.DefaultRamanFraction(rr.Model.Kind)) ? MaterialLibrary.DefaultRamanFraction(rr.Model.Kind) : med.RamanFraction);
                if (med.Raman == null) med.RamanFraction = 0;
            }
            if ((e.Json.Has("fR") || Find(c, e, "fR") != null || c.Ov.FindModifiers("element", e.Id, e.Type, "fR").Count > 0) && med.Raman != null)
                med.RamanFraction = Num(c, e, "fR", med.RamanFraction);   // the element's own Raman fraction
            {
                var ramanAdds = c.Ov.FindModifiers("element", e.Id, e.Type, "raman");   // add-mode Raman responses of this element (fR unchanged)
                if (ramanAdds.Count > 0)
                {
                    med.Raman = AddDelayedResponses(c, med.Raman, ramanAdds);
                    foreach (var r in ramanAdds) WarnModifier(c, r, "element " + e.Id, med.Raman.Description + ", fR = " + med.RamanFraction.ToString("G3", CultureInfo.InvariantCulture));
                }
            }
            var ssr = Find(c, e, "selfSteepening");
            if (ssr != null) med.EnableSelfSteepening = ssr.RawValue.AsBool();
            else if (e.Json.Has("selfSteepening")) med.EnableSelfSteepening = e.Json.GetBool("selfSteepening", med.EnableSelfSteepening);   // the element's own switch (fibres pass theirs on)
            // time responses: global adds, element adds, and replace rules (which switch the built-in Kerr off)
            foreach (var r in c.Ov.FindAdditive("global", null, null, "timeResponse").Concat(c.Ov.FindAdditive("element", e.Id, e.Type, "timeResponse")))
            {
                c.Used.Add(r);
                var resp = c.Reg.Create<ITimeDomainResponse>("timeResponse", r.Model);
                med.ExtraResponses.Add(resp);
                c.Out.Provenance.Record("element:" + e.Id, "timeResponse (added)", resp.Description, r.Source, r.Origin);
            }
            if (e.Json.Has("timeResponse"))
            {
                var spec = ModelSpec.FromJson(e.Json["timeResponse"], ModelSource.SystemData, "element " + e.Id + ".timeResponse");
                med.ExtraResponses.Add(c.Reg.Create<ITimeDomainResponse>("timeResponse", spec));
            }
            var rep = Find(c, e, "timeResponse") ?? c.Ov.FindReplace("global", null, null, "timeResponse");
            if (rep != null)
            {
                c.Used.Add(rep);
                med.ReplaceKerr = true;
                med.ExtraResponses.Clear();
                var resp = c.Reg.Create<ITimeDomainResponse>("timeResponse", rep.Model);
                med.ExtraResponses.Add(resp);
                c.Out.Provenance.Record("element:" + e.Id, "timeResponse (replaces Kerr)", resp.Description, rep.Source, rep.Origin);
            }
            if (Bool(c, e, "replaceKerr", false)) med.ReplaceKerr = true;
            // photo-ionisation and plasma (element "ionization" > override > physics.ionization)
            var ionOv = Find(c, e, "ionization");
            JsonValue ionV = ionOv != null ? ionOv.RawValue : e.Json.Has("ionization") ? e.Json["ionization"] : c.Run.Physics.Ionization;
            bool ionOn = ionV != null && !ionV.IsNull && (ionV.Kind == JsonKind.Object || (ionV.Kind == JsonKind.Bool && ionV.AsBool()));
            // user populations (override property population): coupled ones run with the plasma, the others as responses of their own
            var populations = c.Run.Physics.Nonlinear ? CollectPopulations(c, e, m, ce) : new List<PopulationResponse>();
            if (!c.Run.Physics.Nonlinear)
                foreach (var r in c.Ov.Rules.Where(r => !r.IsLayerRule && string.Equals(r.Property, "population", StringComparison.OrdinalIgnoreCase) && (r.Matches("element", e.Id, e.Type) || r.Matches("material", m.Name, null) || r.Matches("global", null, null))))
                {
                    c.Used.Add(r);
                    c.Out.Warnings.Add("Override " + r.Target + " / population (" + r.Origin + ") on element " + e.Id + ": physics.nonlinear is false, so the population is not applied (it acts in the nonlinear segment).");
                }
            var coupledPops = populations.Where(p => p.Model.CouplesToPlasma).ToList();
            if (coupledPops.Count > 0 && !(ionOn && c.Run.Physics.Nonlinear))
                throw new ModelException(coupledPops[0].Model.Origin + ": \"couplesTo\": \"plasma\" needs photo-ionisation on element " + e.Id + " (\"ionization\" on the element, an override, or physics.ionization); it has none. Switch it on, or remove couplesTo.");
            if (ionOn && c.Run.Physics.Nonlinear)
            {
                // the numbers of the object can be overridden one by one (rules on "ionization.sigmaK", "ionization.bandGapEv", ...)
                var ionObj = OverlayNested(c, e, ionV.Kind == JsonKind.Object ? ionV.AsObject() : null, "ionization", key => IonizationBase(m, key));
                var pr = PlasmaResponse.For(m, c.Omega0, ionObj, out var ionNote);
                if (ionNote != null) ce.Notes.Add(ionNote);
                ApplyIonizationRateRules(c, e, m, pr, ce);
                ApplyStateRateRules(c, e, m, pr, ce);
                if (coupledPops.Count > 0)
                {
                    if (pr.Integrator == RateIntegrator.Exponential)
                        throw new ModelException("element " + e.Id + ": ionization.integrator \"exponential\" cannot integrate the population " + string.Join(", ", coupledPops.Select(p => p.Model.Label)) + " coupled to the plasma; use \"rk4\" (or leave the integrator unset, the compiler then uses rk4)");
                    pr.Populations.AddRange(coupledPops);
                    if (pr.Integrator != RateIntegrator.Rk4)
                    {
                        pr.Integrator = RateIntegrator.Rk4;
                        ce.Notes.Add("population " + string.Join(", ", coupledPops.Select(p => p.Model.Label)) + " is coupled to the plasma: the plasma is integrated with rk4 together with the states (ionization.integrator was euler)");
                    }
                }
                if (pr.Integrator == RateIntegrator.Exponential && pr.Hooks != null && !pr.Hooks.IsEmpty)
                    throw new ModelException("element " + e.Id + ": ionization.integrator \"exponential\" takes the built-in avalanche and recombination only, but user recombination / avalanche rules apply (" + pr.Hooks.Description + "); use \"rk4\"");
                ApplyPlasmaIndexRules(c, e, m, pr, ce);
                CheckCoupledPersist(e, pr.Persistence, coupledPops);
                if (pr.Persistence != null)
                {
                    if (pr.Hooks?.ReadsSignals != null)
                        throw new ModelException("element " + e.Id + ": ionization.persist cannot evaluate a user rate that reads signals over the dark gap (a signal is known in the time window only). Remove persist, or write the rate without signals.");
                }
                med.ExtraResponses.Add(pr);
                if (pr.Integrator == RateIntegrator.Exponential)
                    ce.Notes.Add("ionization.integrator exponential: avalanche and recombination are integrated exactly over each step and the density is taken at the sample time (forward Euler lags half a step); the CPU and the device plasma kernels both take this step");
                if (pr.Integrator == RateIntegrator.Rk4)
                    ce.Notes.Add("ionization.integrator rk4: the electron density is integrated with classical Runge-Kutta, sub-steps so that rate x step <= " + RateSystem.MaxRateStep.ToString(CultureInfo.InvariantCulture) + ", the intensity interpolated linearly between samples (forward Euler on the time grid is the default); the element runs on the CPU");
                c.Out.Provenance.Record("element:" + e.Id, "ionization", pr.Description, ionOv?.Source ?? ModelSource.SystemData, ionOv?.Origin ?? (e.Json.Has("ionization") ? "system file" : "run spec physics.ionization"));
                ReportIonizationCatalogue(c, e, m, ionObj);
            }
            foreach (var p in populations.Where(p => !p.Model.CouplesToPlasma)) med.ExtraResponses.Add(p);

            bool wantNl = c.Run.Physics.Nonlinear && Bool(c, e, "nonlinear", !isGap) && med.IsActive && ce.LengthM > 0; // gaps are linear unless asked
            if (tiltDeg > 0 && !(wantNl && med.ExtraResponses.Any(r => r is Chi2Response)))
                throw new ModelException("element '" + e.Id + "': pulseFrontTiltDeg models THz generation by optical rectification and needs a chi2 time response (\"timeResponse\": {\"kind\": \"chi2\", \"deffPmPerV\": ...}) on a nonlinear bulk element.");
            // a time-varying index needs a segment: added to the element's responses (after a replace-mode timeResponse rule, which it
            // survives), or, where the element is linear (physics.nonlinear false, nonlinear false, nothing nonlinear), alone with Kerr off
            bool tviOnly = false;
            if (tvi != null && ce.LengthM > 0)
            {
                if (wantNl) med.ExtraResponses.Add(tvi);
                else { med = TimeVaryingIndexMedium(tvi); wantNl = true; tviOnly = true; ce.Notes.Add("time-varying index: the element is propagated in a segment that holds only the time-varying part (Kerr, Raman and other responses off), as it is linear otherwise"); }
                c.Out.Provenance.Record("element:" + e.Id, "index (time-varying part)", tvi.Description, m.Provenance.TryGetValue("index", out var tvp) ? tvp.Source : ModelSource.SystemOverride, "material " + m.Name);
            }
            var props = ReadSpatialProperties(c, e);
            // transverse (spatial) model: element > override > run default (physics.transverse)
            var tvOv = Find(c, e, "transverse");
            var tv = Transverse.TransverseSpec.FromJson(tvOv != null ? tvOv.RawValue : e.Json.Has("transverse") ? e.Json["transverse"] : c.Run.Physics.Transverse);
            // fidelity quick: the 1-D beam model replaces the spatial model where the element has a beam to take over
            if (tv.IsSpatial && c.Run.Fidelity.CollapseTransverse && !c.Run.Raw.Has("coherence") && CanCollapseTransverse(c))
            {
                c.Out.Notes.Add("element " + e.Id + ": fidelity quick uses the 1-D beam model instead of the " + tv.Model + " transverse model (self-focusing, diffraction and wavefront structure are not modelled)");
                tv = Transverse.TransverseSpec.FromJson(null);
                lock (c.Run.Fidelity.CollapsedElements) c.Run.Fidelity.CollapsedElements.Add(e.Id);
            }
            if (tv.IsSpatial && wantNl && med.HasCubicAnisotropy && tv.Polarization == "scalar")
                throw new ModelException("element '" + e.Id + "': the cubic Kerr anisotropy (kerrAnisotropy " + med.KerrAnisotropy.ToString("G4", CultureInfo.InvariantCulture) + ") generates the orthogonal polarisation (XPW), which transverse.polarization \"scalar\" would drop; use \"auto\" or \"vector\", or set kerrAnisotropy 0");
            if (tv.IsSpatial && wantNl && med.HasCubicAnisotropy && tv.Polarization == "auto")
                ce.Notes.Add("cubic Kerr anisotropy: the transverse grid holds both polarisations (vector), as the cross-polarised wave needs them");
            if (tiltDeg > 0 && tv.IsSpatial)
                throw new ModelException("element '" + e.Id + "': pulseFrontTiltDeg is a 1-D model; remove \"transverse\" (the walk-off of the THz across the beam is not modelled).");
            if (tv.IsSpatial)
            {
                var sb = new Transverse.SpatialBulkElement { Spec = tv, Medium = wantNl ? med : null, Material = m, LengthM = ce.LengthM, Properties = props };
                sb.Background.AddRange(background);
                var bs = Model(c, e, "beam", out var bsrc2);
                if (bs == null && c.Track != null) { sb.Beam = TrackedBeam(c, m.IndexAt(c.Omega0)); sb.BeamFromTracking = true; sb.TrackedIndex = m.IndexAt(c.Omega0); ce.Notes.Add("beam: the tracked Gaussian beam (" + sb.Beam.Description + ")"); }
                else if (bs == null) { var ib = c.Out.InputBeam; if (ib != null) bs = ModelSpec.FromJson(ib, ModelSource.SystemData, "inputBeam"); }
                if (bs != null)
                {
                    bs = BeamSpec(c, bs, () => m.IndexAt(c.Omega0));
                    sb.Beam = c.Reg.Create<IBeamModel>("beam", bs);
                }
                ce.Active = sb;
                c.Out.Provenance.Record("element:" + e.Id, "transverse", tv.Model + (tv.Model == "radial" ? " (" + tv.Points + " points)" : " (" + tv.Nx + " x " + tv.Ny + ")") + ", transport " + tv.Transport, tvOv?.Source ?? ModelSource.SystemData, tvOv?.Origin ?? "system file");
                if (wantNl && med.EffectiveRamanFraction > 0) c.Out.Provenance.Record("element:" + e.Id, "raman", med.Raman.Description + ", fR = " + med.RamanFraction.ToString("G3", CultureInfo.InvariantCulture), rr?.Source ?? ModelSource.MaterialDefault, rr?.Origin ?? "material " + m.Name);
                if (wantNl && !tviOnly) ReportNonlinearCatalogue(c, e, m, med, n2r != null || n2InElement, kar != null || e.Json.Has("kerrAnisotropy"), rr != null);
                return;
            }
            IBeamModel beam = null; bool beamTracked = false;
            if (wantNl)
            {
                var bspec = Model(c, e, "beam", out var bsrc);
                if (bspec == null && c.Track != null)
                {
                    beam = TrackedBeam(c, m.IndexAt(c.Omega0)); beamTracked = true;
                    c.Out.Provenance.Record("element:" + e.Id, "beam", beam.Description + " (tracked)", ModelSource.EngineDefault, "Gaussian beam tracking");
                    ce.Notes.Add("beam: the tracked Gaussian beam (" + beam.Description + ")");
                }
                else if (bspec == null)
                {
                    var ib = c.Out.InputBeam;
                    if (ib != null) { bspec = ModelSpec.FromJson(ib, c.Run.InputBeam != null ? ModelSource.RunOverride : ModelSource.SystemData, "inputBeam"); bsrc = bspec.Source; ce.Notes.Add("no beam on this element: using inputBeam (z measured from the element start)"); }
                }
                if (bspec != null)
                {
                    bspec = BeamSpec(c, bspec, () => m.IndexAt(c.Omega0));
                    beam = c.Reg.Create<IBeamModel>("beam", bspec);
                    c.Out.Provenance.Record("element:" + e.Id, "beam", beam.Description, bsrc, bspec.Origin);
                }
                else if (beam == null && tvi != null)
                {
                    // the time-varying index needs no intensity: a nominal beam (1 m^2) carries the segment
                    if (!tviOnly)
                    {
                        c.Out.Warnings.Add("Element '" + e.Id + "' is nonlinear (n2 = " + med.N2.ToString("G3", CultureInfo.InvariantCulture) + ") but has no beam; its Kerr and other intensity-driven responses are left out (the time-varying index is kept). Add \"beam\" (or inputBeam).");
                        med = TimeVaryingIndexMedium(tvi); tviOnly = true;
                    }
                    beam = new ConstantBeam { Wx = Math.Sqrt(2 / Math.PI), Wy = Math.Sqrt(2 / Math.PI), Area = 1.0 };
                    ce.Notes.Add("time-varying index without a beam: a nominal beam of 1 m^2 carries the segment (the reported peak intensity is not meaningful)");
                }
                else if (beam == null)
                {
                    c.Out.Warnings.Add("Element '" + e.Id + "' is nonlinear (n2 = " + med.N2.ToString("G3", CultureInfo.InvariantCulture) + ") but has no beam; propagated linearly. Add \"beam\" (or inputBeam).");
                    wantNl = false;
                }
            }
            if (props != null) ApplySpatialPropertiesIn1D(c, e, ce, props, beam, med, background, ref wantNl);
            if (wantNl)
            {
                var seg = new NonlinearSegment { Medium = med, Beam = beam, LengthM = ce.LengthM, Material = m, BeamFromTracking = beamTracked, TrackedIndex = m.IndexAt(c.Omega0) };
                seg.ThzSplitRad = tiltDeg > 0 ? tiltSplit : ThzSplitRad(c, e, m);
                seg.TiltedPulseFront = tiltDeg > 0;
                string lensMode = Str(c, e, "kerrLens", "off");
                if (lensMode != "off")
                {
                    if (lensMode != "peak" && lensMode != "pulseWeighted") throw new ModelException("element '" + e.Id + "': kerrLens must be \"off\", \"peak\" or \"pulseWeighted\" (got \"" + lensMode + "\")");
                    string lensModel = Str(c, e, "kerrLensModel", "secondMoment");
                    if (lensModel != "secondMoment" && lensModel != "paraxial") throw new ModelException("element '" + e.Id + "': kerrLensModel must be \"secondMoment\" or \"paraxial\" (got \"" + lensModel + "\")");
                    if (!(beam is GaussianBeam)) c.Out.Warnings.Add("Element '" + e.Id + "': kerrLens needs a gaussian beam model (or the tracked beam); it is ignored for " + (beam?.Description ?? "no beam") + ".");
                    else if (med.ReplaceKerr || med.N2 <= 0) ce.Notes.Add("kerrLens: no Kerr index in this element, nothing to focus");
                    else { seg.KerrLens = lensMode; seg.KerrLensModel = lensModel; }
                }
                seg.Background.AddRange(background);
                ce.Nonlinear = seg;
                if (med.EffectiveRamanFraction > 0) c.Out.Provenance.Record("element:" + e.Id, "raman", med.Raman.Description + ", fR = " + med.RamanFraction.ToString("G3", CultureInfo.InvariantCulture), rr?.Source ?? ModelSource.MaterialDefault, rr?.Origin ?? "material " + m.Name);
                if (!tviOnly) ReportNonlinearCatalogue(c, e, m, med, n2r != null || n2InElement, kar != null || e.Json.Has("kerrAnisotropy"), rr != null);
            }
            else ce.Pre.AddRange(background);
        }

        /// <summary>The medium of an element that is linear apart from its time-varying index: Kerr, Raman and self-steepening off.</summary>
        private static NonlinearMedium TimeVaryingIndexMedium(TimeVaryingIndexResponse tvi)
        {
            var m = new NonlinearMedium { N2 = 0, ReplaceKerr = true, EnableRaman = false, EnableSelfSteepening = false };
            m.ExtraResponses.Add(tvi);
            return m;
        }

        /// <summary>When an index or attenuation rule of the element's material reads the element, the pass or time, bind a copy of the
        /// material to a <see cref="ModifierContext"/> of this element (<paramref name="m"/> becomes the copy) and return the time-varying
        /// part as a response (null when no rule reads time). docs/reference/models.md#time-in-the-index.</summary>
        private static TimeVaryingIndexResponse BindElementMaterial(Ctx c, SystemElement e, CompiledElement ce, ref Material m)
        {
            if (!ElementMaterial.IsContextual(m)) return null;
            string key = m.Name ?? "";
            c.PassCount.TryGetValue(key, out int pass);
            c.PassCount[key] = pass + 1;
            var ctx = new ModifierContext(e.Id, key, c.Reg.Signals) { Pass = pass };
            m = ElementMaterial.Bind(m, ctx);
            ce.IndexContext = ctx;
            if (!ElementMaterial.UsesTime(m))
            {
                ce.Notes.Add("index / attenuation of material " + key + ": evaluated for this element (pass counted over the elements of " + key + ", loop round trips included)");
                return null;
            }
            var mods = new List<ValueModifier>();
            if (m.Index is ModifiedIndex mi) mods.AddRange(mi.Modifiers);
            for (var a = m.Attenuation; a != null;)
            {
                if (a is ModifiedAttenuation ma) { mods.AddRange(ma.Modifiers); a = ma.Base; }
                else if (a is ModifiedIndex ai && !ReferenceEquals(a, m.Index)) { mods.AddRange(ai.Modifiers); a = null; }
                else a = null;
            }
            bool carrier = mods.Any(x => x.UsesTime && x.Rule?.Model != null && x.Rule.Model.Json.GetBool("carrierResolved", false));
            var tvi = new TimeVaryingIndexResponse(ctx, m.Index, m.Attenuation, carrier);
            ce.Notes.Add("index / attenuation of material " + key + " depends on time: the static part is taken at t = 0, t_lab = the entry time of the pulse frame; the change from it, at the carrier, is a time-domain response of the element");
            return tvi.Any ? tvi : null;
        }

        /// <summary>A material whose index or attenuation rules read the element, the pass or time is evaluated per element in the elements that
        /// propagate through it (bulk, gap, medium, plates, fibres). Other elements of that material use the value at t = 0, pass 0: say so.</summary>
        private static void WarnContextualMaterialsOutsideBulk(Ctx c)
        {
            foreach (var kv in c.Out.Materials)
            {
                if (!ElementMaterial.IsContextual(kv.Value)) continue;
                var others = c.Out.Elements.Where(x => x.IndexContext == null && x.Source != null && string.Equals(x.Source.Json.GetString("material", null), kv.Key, StringComparison.OrdinalIgnoreCase)).Select(x => x.Id + " (" + x.Type + ")").Distinct().ToList();
                if (others.Count > 0)
                    c.Out.Warnings.Add("Material " + kv.Key + " has an index or attenuation override that reads the element, the pass or time; element(s) " + string.Join(", ", others)
                        + " use the material outside a bulk propagation and take the value at t = 0, t_lab = 0, pass 0. Only bulk, gap, medium, plate and fibre elements evaluate it per element and pass.");
            }
        }

        /// <summary>Transverse (lab x, y) components of the cubic axes [100], [010], [001] for a crystal cut with the propagation direction
        /// <paramref name="cutAxis"/> = [h, k, l] (default [001]); the lab x axis is the in-plane reference axis (the projection of [100], or of [010]
        /// for a [100] cut) rotated by <paramref name="azimuthDeg"/> about the propagation direction, y = z x x. Returns [axis, 0/1].</summary>
        internal static double[,] CubicAxesInLab(double[] cutAxis, double azimuthDeg, string id)
        {
            double[] n = cutAxis ?? new double[] { 0, 0, 1 };
            if (n.Length != 3) throw new ModelException("element '" + id + "': kerrCutAxis needs three numbers [h, k, l]");
            double nn = Math.Sqrt(n[0] * n[0] + n[1] * n[1] + n[2] * n[2]);
            if (!(nn > 0)) throw new ModelException("element '" + id + "': kerrCutAxis must not be [0, 0, 0]");
            for (int i = 0; i < 3; i++) n[i] /= nn;
            double[] r = Math.Abs(n[0]) < 0.99 ? new double[] { 1, 0, 0 } : new double[] { 0, 1, 0 };
            double rn = r[0] * n[0] + r[1] * n[1] + r[2] * n[2];
            var e1 = new double[3]; for (int i = 0; i < 3; i++) e1[i] = r[i] - rn * n[i];
            double l1 = Math.Sqrt(e1[0] * e1[0] + e1[1] * e1[1] + e1[2] * e1[2]); for (int i = 0; i < 3; i++) e1[i] /= l1;
            double[] Cross(double[] a, double[] b) => new[] { a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0] };
            var e2 = Cross(n, e1);
            double ph = azimuthDeg * Math.PI / 180, cp = Math.Cos(ph), sp = Math.Sin(ph);
            var x = new double[3]; for (int i = 0; i < 3; i++) x[i] = cp * e1[i] + sp * e2[i];
            var y = Cross(n, x);
            var u = new double[3, 2];
            for (int a = 0; a < 3; a++) { u[a, 0] = x[a]; u[a, 1] = y[a]; }   // component a of x is x . (unit vector of axis a)
            return u;
        }

        /// <summary>indexProfile / absorptionProfile / n2Scale of an element (docs/reference/spatial-properties.md).</summary>
        private static readonly HashSet<string> ReadsSpatialProperties = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "bulk", "medium", "gap", "plate", "window", "ndFilter", "thinFilmPolarizer", "faradayRotator", "gain", "amplifier" };

        /// <summary>indexProfile / absorptionProfile / n2Scale are declared on every element but read by a few: say so where another element has one.</summary>
        private static void WarnUnreadSpatialProperties(Ctx c, SystemElement e)
        {
            if (ReadsSpatialProperties.Contains(e.Type)) return;
            foreach (var key in new[] { "indexProfile", "absorptionProfile", "n2Scale" })
                if (e.Json.Has(key))
                    c.Out.Warnings.Add("element '" + e.Id + "' (" + e.Type + "): \"" + key + "\" is not used by this element type and is ignored; only bulk / gap, plate, ndFilter, thinFilmPolarizer, faradayRotator, gain and amplifier read it (docs/reference/spatial-properties.md).");
        }

        private static SpatialProperties ReadSpatialProperties(Ctx c, SystemElement e)
        {
            ISpatialField F(string key)
            {
                var f = ResolveField(c, e, key, key == "n2Scale" ? 1.0 : 0.0, out var src, out var origin);
                if (f == null) return null;
                c.Out.Provenance.Record("element:" + e.Id, key, f.Description, src, origin);
                return f;
            }
            var p = new SpatialProperties { IndexChange = F("indexProfile"), Absorption = F("absorptionProfile"), N2Scale = F("n2Scale") };
            return p.Any ? p : null;
        }

        /// <summary>
        /// Without a transverse model the beam has no transverse structure: absorption and n2 scale are averaged over
        /// the beam (Gaussian beam model; intensity-weighted for alpha, intensity^2-weighted for n2) along z; an index
        /// change only shifts the phase / group delay on axis and is not applied (note).
        /// </summary>
        private static void ApplySpatialPropertiesIn1D(Ctx c, SystemElement e, CompiledElement ce, SpatialProperties props, IBeamModel beam, NonlinearMedium med, List<LinearTerm> background, ref bool wantNl)
        {
            double L = ce.LengthM; int nz = 48, ng = 24;
            if (beam == null)
            {
                var bs = Model(c, e, "beam", out _);
                if (bs != null)
                {
                    bs = BeamSpec(c, bs);
                    try { beam = c.Reg.Create<IBeamModel>("beam", bs); } catch { beam = null; }
                }
            }
            double Avg(ISpatialField f, double z, int power)
            {
                if (beam == null) return f.At(0, 0, z);
                double wx = beam.RadiusX(z), wy = beam.RadiusY(z), s = 0, sw = 0;
                var xs = new List<double>(); var ys = new List<double>(); var ws = new List<double>();
                for (int i = 0; i < ng; i++) for (int j = 0; j < ng; j++)
                {
                    double x = (i - (ng - 1) / 2.0) / ng * 6 * wx, y = (j - (ng - 1) / 2.0) / ng * 6 * wy;
                    xs.Add(x); ys.Add(y); ws.Add(Math.Pow(Math.Exp(-2 * (x * x / (wx * wx) + y * y / (wy * wy))), power));
                }
                var v = f.AtPoints(xs.ToArray(), ys.ToArray(), z);
                for (int k = 0; k < v.Length; k++) { s += ws[k] * v[k]; sw += ws[k]; }
                return s / sw;
            }
            string how = beam == null ? "on axis (no beam model)" : "averaged over the Gaussian beam";
            if (props.Absorption != null && L > 0)
            {
                double integ = 0;
                for (int k = 0; k < nz; k++) integ += Avg(props.Absorption, L * (k + 0.5) / nz, 1) * L / nz;
                background.Add(new FlatLossTerm(Math.Exp(-integ), "absorption", "absorptionProfile " + how));
                ce.Notes.Add(string.Format(CultureInfo.InvariantCulture, "absorptionProfile {0}: T = {1:G6} (use a transverse model for the spatial shaping it causes)", how, Math.Exp(-integ)));
            }
            if (props.N2Scale != null && wantNl && L > 0)
            {
                double sc = 0; for (int k = 0; k < nz; k++) sc += Avg(props.N2Scale, L * (k + 0.5) / nz, 2) / nz;
                med.N2 *= sc;   // Kerr, the delayed (Raman) fraction of n2 and the cubic anisotropy are all fractions of n2
                med.N4 *= sc; med.N6 *= sc;   // the higher-order Kerr follows the same factor
                bool scalesRot = med.Rotational != null;
                if (scalesRot) med.Rotational = new ScaledAnisotropicResponse(med.Rotational, sc);
                ce.Notes.Add(string.Format(CultureInfo.InvariantCulture, "n2Scale {0} (intensity^2-weighted): every third-order response x {1:G5} (Kerr with n4 and n6, Raman{2}{3})", how, sc,
                    scalesRot ? ", rotational Raman" : "", med.ExtraResponses.Count > 0 ? "; user-defined responses are not scaled" : ""));
            }
            if (props.IndexChange != null)
                ce.Notes.Add("indexProfile has no effect in a 1-D element (a uniform index change is only a phase); add \"transverse\": {\"model\": \"radial\"} (or cartesian) to see lensing / guiding");
        }

        private static void CompileInterface(Ctx c, SystemElement e, CompiledElement ce, string type)
        {
            string mode = Str(c, e, "mode", type == "mirror" ? "reflect" : type == "grating" ? "diffract" : "refract").ToLowerInvariant();
            var before = GetMaterial(c, Str(c, e, "before", "Air"));
            var after = GetMaterial(c, Str(c, e, "after", mode == "refract" ? "Air" : Str(c, e, "before", "Air")));

            // coating: override (object or name) > element (object or name) > none
            ICoating coating = null; string coatingDesc = null; JsonObject coatingJson = null;
            var cr = Find(c, e, "coating");
            JsonValue cv = cr != null ? cr.RawValue : e.Json["coating"];
            if (cv != null && !cv.IsNull)
            {
                JsonObject co;
                if (cv.Kind == JsonKind.String)
                {
                    string name = cv.AsString();
                    co = null;
                    foreach (var kv in c.Sys.Coatings) if (string.Equals(kv.Key, name, StringComparison.OrdinalIgnoreCase)) co = kv.Value.AsObject();
                    if (co == null && (name.Equals("none", StringComparison.OrdinalIgnoreCase) || name.Length == 0)) co = new JsonObject().Set("kind", "none");
                    if (co == null) throw new JsonException("coating \"" + name + "\" is not defined in the system's \"coatings\" section.");
                    if (!co.Has("name")) { var named = new JsonObject(); foreach (var kn in co) named.Set(kn.Key, kn.Value); co = named.Set("name", name); }   // a copy: the system's "coatings" stay as written
                }
                else co = cv.AsObject();
                if (co.Has("nonlinear") && mode != "reflect")
                    throw new JsonException("coating.nonlinear acts in reflection only (a mirror, or an interface with mode \"reflect\"); this " + type + " has mode \"" + mode + "\" -- remove \"nonlinear\" or use mode \"reflect\".");
                coating = CoatingFactory.Create(co, n => GetMaterial(c, n), c.Omega0, "element " + e.Id + ".coating", allowNonlinear: mode == "reflect", perturb: LayerRules(c, e, co, "coating", allowTime: mode == "reflect"));
                coatingJson = co;
                coatingDesc = coating.Description;
                c.Out.Provenance.Record("element:" + e.Id, "coating", coating.Description, cr?.Source ?? ModelSource.SystemData, cr?.Origin ?? "system file");
            }
            else if (mode == "reflect" && !e.Json.Has("after") && ResolveSubstrate(c, e) == null)
            {
                coating = CoatingFactory.Create(new JsonObject().Set("kind", "ideal").Set("R", 1.0), n => GetMaterial(c, n), c.Omega0, "element " + e.Id);
                ce.Notes.Add("mirror without coating or substrate: ideal R = 1");
            }
            else if (mode == "diffract")
            {
                double eff = Num(c, e, "efficiency", 1.0);
                coating = CoatingFactory.Create(new JsonObject().Set("kind", "efficiency").Set("s", Num(c, e, "efficiencyS", eff)).Set("p", Num(c, e, "efficiencyP", eff)), n => GetMaterial(c, n), c.Omega0, "element " + e.Id);
            }

            // angle of incidence (per wavelength from ray tracing, or scalar)
            Func<double, double> aoi;
            var aoiOv = Find(c, e, "aoiRad") ?? Find(c, e, "aoiDeg");
            if (aoiOv != null) { double a = aoiOv.Property.EndsWith("Deg", StringComparison.OrdinalIgnoreCase) ? aoiOv.RawValue.AsDouble() * Math.PI / 180 : aoiOv.RawValue.AsDouble(); aoi = _ => a; }
            else if (e.Json.Has("aoiRad")) aoi = PerOmegaFunction(c, e, "aoiRad", 1.0, 0);
            else if (e.Json.Has("aoiDeg")) aoi = PerOmegaFunction(c, e, "aoiDeg", Math.PI / 180, 0);
            else aoi = _ => 0.0;
            double aoi0 = aoi(c.Omega0);

            // polarisation basis
            double[] basis;
            if (e.Json.Has("kIn") && e.Json.Has("kOut") && e.Json.Has("normal"))
                basis = c.Basis.Surface(Vec3.From(e.Json.GetDoubleArray("kIn")), Vec3.From(e.Json.GetDoubleArray("kOut")), Vec3.From(e.Json.GetDoubleArray("normal")));
            else
                basis = BasisTracker.FromPsi(Angle(c, e, "planeOfIncidence", Math.PI / 2));

            // clip first (at the surface), then the surface itself, then scatter
            ce.Surface = new SurfaceInfo { AoiRad = aoi0, Coating = coatingDesc ?? "bare" };
            AddClip(c, e, ce);
            var substrateSpec = mode == "reflect" ? ResolveSubstrate(c, e) : null;
            if (substrateSpec != null)
                ce.Pre.Add(CompileMirrorSubstrate(c, e, ce, substrateSpec, before, coating, aoi, basis, out after));
            else
            {
                if (ResolveSubstrate(c, e) != null) ce.Notes.Add("substrate: only a reflecting mirror has substrate echoes; ignored");
                ce.Pre.Add(new InterfaceTerm(ce.Label, before, after, coating, mode, aoi, basis) { AngleResolved = c.Run.Physics.AngleResolvedCoatings });
            }
            // a nonlinear coating (coating.nonlinear): its segment runs on the field before the surface's reflection r(omega)
            // a time-varying layer index (layer rules that read time) runs in the same segment; without "nonlinear" the segment holds only that part
            bool tvLayers = coating is StackCoating tvs && CoatingLayerModulation.TimeVaryingLayers(tvs.Layers) != null;
            if (coatingJson != null && (coatingJson.Has("nonlinear") || tvLayers || LayerPopulationRules(c, e, coatingJson, "coating").Count > 0))
                AddCoatingNonlinear(c, e, ce, coatingJson, coating as StackCoating, before, after, aoi0, basis, ce.Pre[ce.Pre.Count - 1]);
            double sigma = Num(c, e, "roughnessRmsM", 0);
            if (sigma > 0) ce.Pre.Add(new ScatterTerm(sigma, before, after, mode, aoi));
            AddCoatingRipple(c, e, ce);
            double scatterDelay = substrateSpec != null && ce.Satellites.Count > 0 ? ce.Satellites[0].DelayS : 0.0;
            AddDelayedScatter(c, e, ce, scatterDelay, ce.Post, new SurfaceGeometry { Before = before, After = after, Aoi = aoi, Mode = mode });
            {
                var lidt = e.Json.Has("lidt") ? LidtSpec.FromJson(e.Json.GetObject("lidt")) : coating?.Lidt ?? (mode == "refract" ? after.Lidt : null) ?? before.Lidt;
                // rules on "lidt.fluenceJPerCm2" / "lidt.pulseDurationS" change the threshold one number at a time (the inherited one is the base)
                var lidtBase = e.Json.Has("lidt") ? e.Json.GetObject("lidt") : lidt?.ToJson();
                var lidtOver = OverlayNested(c, e, lidtBase, "lidt",
                    key => lidt == null ? double.NaN : key == "fluenceJPerCm2" ? lidt.FluenceJPerM2 / 1e4 : key == "pulseDurationS" ? lidt.ReferencePulseDurationS : double.NaN);
                ce.Surface.Lidt = ReferenceEquals(lidtOver, lidtBase) ? lidt : LidtSpec.FromJson(lidtOver);
            }
            // curved mirror / focal length: acts on a carried transverse profile (spatial elements downstream)
            double roc = Num(c, e, "radiusOfCurvatureM", double.NaN);
            bool conicGiven = ReadMirrorConic(c, e, mode, roc, aoi0, out double mirrorKappa);
            double fl = Num(c, e, "focalLengthM", double.IsNaN(roc) ? double.NaN : (mode == "reflect" ? roc / 2 : double.NaN));
            // a curved refracting surface: phase -(n_after - n_before) k0 r^2 / (2 R) on the profile, i.e. a lens of focal length n_before R / (n_after - n_before)
            // in the medium before (SurfaceOpticsElement's phase is k_medium r^2 / 2f), chromatic through n_after(omega) - n_before(omega); the tracker applies
            // the same power (n_after - n_before) / R at the carrier
            Material lensMat = null;
            if (mode == "refract" && double.IsNaN(fl) && !double.IsNaN(roc) && roc != 0)
            {
                double dn = after.IndexAt(c.Omega0) - before.IndexAt(c.Omega0);
                if (Math.Abs(dn) > 1e-12) { fl = before.IndexAt(c.Omega0) * roc / dn; lensMat = after; }
            }
            bool tx = Optics.BeamState.TangentialIsX(Angle(c, e, "planeOfIncidence", Math.PI / 2), out _);
            double fx = double.PositiveInfinity, fy = double.PositiveInfinity;
            if (!double.IsNaN(fl) && fl != 0)
            {
                if (mode == "reflect" && Math.Abs(aoi0) > 1e-9)
                {
                    // off-axis curved mirror: tangential f_t = R cos(theta)/2, sagittal f_s = R / (2 cos(theta))
                    var (ft, fs) = Optics.BeamState.MirrorFocalLengths(2 * fl, Math.Abs(aoi0));
                    fx = tx ? ft : fs; fy = tx ? fs : ft;
                }
                else { fx = fl; fy = fl; }
            }
            double sf = mode == "reflect" ? 2 * Math.Cos(aoi0) : Math.Abs(after.IndexAt(c.Omega0) - before.IndexAt(c.Omega0));
            var surfAb = AberrationFrom(c, e, sf);
            if (!double.IsInfinity(fx) || !double.IsInfinity(fy) || surfAb != null)
            {
                var so = new Optics.SurfaceOpticsElement(mode == "reflect" ? (conicGiven ? "conic mirror" : "curved mirror") : "surface", fx, fy, lensMat, before, c.Omega0, surfAb);
                // a conic constant (normal incidence only): the profile gets the mirror's exact sag; without one the paraxial quadratic phase
                if (conicGiven) { so.MirrorRadiusM = roc; so.MirrorConic = mirrorKappa; ce.Notes.Add("conic mirror: a carried transverse profile gets the reflective sag screen of the conic surface (the tracked beam uses the paraxial f = R / 2)"); }
                ce.Active = so;
            }
        }

        /// <summary>
        /// The mirror's conic constant (dimensionless; 0 sphere, -1 paraboloid), parsed and validated: only a curved reflecting surface at
        /// normal incidence has one (an oblique conic mirror, the off-axis parabola, comes in 1.1). The tracker keeps the paraxial curvature.
        /// </summary>
        private static bool ReadMirrorConic(Ctx c, SystemElement e, string mode, double roc, double aoi0, out double kappa)
        {
            kappa = 0;
            RejectAsphere(e.Json, "element '" + e.Id + "'");
            if (!e.Json.Has("conicConstant") || e.Json["conicConstant"].IsNull) return false;
            string where = "element '" + e.Id + "'.conicConstant";
            if (e.Json["conicConstant"].Kind != JsonKind.Number || double.IsNaN(e.Json.GetDouble("conicConstant", double.NaN)) || double.IsInfinity(e.Json.GetDouble("conicConstant", double.NaN)))
                throw new JsonException(where + " must be a number (dimensionless; 0 = sphere, -1 = paraboloid).");
            kappa = Num(c, e, "conicConstant", 0);
            // 0 (a sphere) is accepted wherever a mirror is (as before); on a curved mirror at normal incidence it asks for the sphere's exact sag
            if (kappa == 0 && (mode != "reflect" || double.IsNaN(roc) || roc == 0 || Math.Abs(aoi0) > 1e-9)) return false;
            if (mode != "reflect") throw new JsonException(where + " is for a mirror; a refracting face takes conicConstant inside faces.front / faces.back.");
            if (double.IsNaN(roc) || roc == 0) throw new JsonException(where + " is given on a flat mirror: a conic constant changes a curved surface, so give radiusOfCurvatureM too.");
            if (Math.Abs(aoi0) > 1e-9) throw new JsonException(where + " is for a mirror at normal incidence; an oblique mirror with a conic constant (the off-axis parabola) comes in 1.1.");
            return true;
        }

        private static void AddClip(Ctx c, SystemElement e, CompiledElement ce)
        {
            double wx = Num(c, e, "beamRadiusXM", Num(c, e, "beamRadiusM", double.NaN));
            double wy = Num(c, e, "beamRadiusYM", Num(c, e, "beamRadiusM", wx));
            var bspec = Model(c, e, "beam", out _);
            if (double.IsNaN(wx) && bspec != null)
            {
                bspec = BeamSpec(c, bspec);
                var b = c.Reg.Create<IBeamModel>("beam", bspec); wx = b.RadiusX(0); wy = b.RadiusY(0);
            }
            if (double.IsNaN(wx) && c.Track != null) { wx = c.Track.RadiusX; wy = c.Track.RadiusY; }
            if (ce.Surface != null) { ce.Surface.BeamRadiusXM = wx; ce.Surface.BeamRadiusYM = wy; }
            IAperture ap = null;
            var apSpec = Model(c, e, "aperture", out _);
            if (apSpec != null) ap = c.Reg.Create<IAperture>("aperture", apSpec);
            else
            {
                double sd = Num(c, e, "semiDiameterM", double.NaN);
                if (double.IsNaN(sd) && e.Json.Has("clearApertureM")) sd = Num(c, e, "clearApertureM", double.NaN) / 2;
                if (!double.IsNaN(sd) && sd > 0) ap = new CircularAperture(sd);
            }
            if (ap == null) return;
            if (double.IsNaN(wx)) { ce.Notes.Add("aperture given but no beam radius at the surface: clipping not evaluated"); return; }
            var bxs = c.Sys.PerWavelength(e, "beamRadiusM");
            if (bxs != null && bxs.Value.Values.Length > 1)
            {
                double dxM = Num(c, e, "decenterXM", 0), dyM = Num(c, e, "decenterYM", 0);
                var t = bxs.Value.Values.Select(w => ap.PowerTransmission(w, w, dxM, dyM)).ToArray();
                ce.Pre.Add(MakeLoss(bxs.Value.Omega, t, "clip", ap.Description + " (lambda-dependent beam size)"));
            }
            else
            {
                double t = ap.PowerTransmission(wx, wy, Num(c, e, "decenterXM", 0), Num(c, e, "decenterYM", 0));
                if (t < 1 - 1e-15) ce.Pre.Add(new FlatLossTerm(t, "clip", ap.Description + " on w = " + (wx * 1e3).ToString("G4", CultureInfo.InvariantCulture) + " mm"));
            }
        }

        private static void CompileGratingPair(Ctx c, SystemElement e, CompiledElement ce)
        {
            double lpm = e.Json.Has("linesPerMm") ? Num(c, e, "linesPerMm", 0) * 1e3 : Num(c, e, "linesPerM", double.NaN);
            if (double.IsNaN(lpm)) throw new JsonException("gratingPair needs linesPerMm (or linesPerM).");
            double aoi = Angle(c, e, "aoi", double.NaN);
            if (double.IsNaN(aoi)) throw new JsonException("gratingPair needs aoiDeg (or aoiRad).");
            double g = Num(c, e, "separationM", double.NaN);
            if (double.IsNaN(g)) throw new JsonException("gratingPair needs separationM (perpendicular distance; negative for a stretcher).");
            int order = (int)Num(c, e, "order", -1), passes = (int)Num(c, e, "passes", 2);
            // without a propagating order at the carrier the whole spectrum would be removed silently (energy null downstream)
            double sinD = Math.Abs(order == 0 ? -1 : order) * 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / c.Omega0 / (1.0 / lpm) - Math.Sin(aoi);
            if (Math.Abs(sinD) >= 1)
                throw new JsonException(string.Format(CultureInfo.InvariantCulture, "gratingPair '{0}': order {1} does not propagate at the carrier ({2:G5} nm, {3:G5} l/mm, AOI {4:G4} deg: sin(theta_d) = {5:G4}); use fewer lines per mm or another angle",
                    e.Id, order, 2e9 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / c.Omega0, lpm * 1e-3, aoi * 180 / Math.PI, sinD));
            var t = new GratingPairTerm(lpm, aoi, g, order, passes, 1.0);
            ce.Pre.Add(t);
            ce.LengthM = Math.Abs(g) * passes * 2;
            double eff = Num(c, e, "efficiency", 1.0);
            if (eff < 1) ce.Pre.Add(new FlatLossTerm(Math.Pow(eff, 2 * passes), "grating", "grating efficiency " + eff.ToString("G4", CultureInfo.InvariantCulture) + " x " + (2 * passes) + " diffractions"));
            c.Out.Provenance.Record("element:" + e.Id, "dispersion", t.Description, ModelSource.SystemData, "system file (analytic Treacy)");
        }

        private static void CompileChirpedMirror(Ctx c, SystemElement e, CompiledElement ce)
        {
            if (CompileChirpedMirrorCoating(c, e, ce)) return;   // a coating stack instead of the polynomial phase (Engine/CompilerSplitterCoating.cs)
            int bounces = (int)Num(c, e, "bounces", 1);
            double wr = e.Json.Has("referenceWavelengthM") ? 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / Num(c, e, "referenceWavelengthM", 0) : c.Omega0;
            var t = new PolynomialPhaseTerm(ce.Label + " (" + bounces + " bounces)", wr, 0, bounces * (Num(c, e, "gddS2", 0) + Num(c, e, "gddFs2", 0) * 1e-30),
                bounces * (Num(c, e, "todS3", 0) + Num(c, e, "todFs3", 0) * 1e-45), bounces * (Num(c, e, "fodS4", 0) + Num(c, e, "fodFs4", 0) * 1e-60));
            ce.Pre.Add(t);
            double R = Num(c, e, "reflectance", 1.0);
            if (R < 1) ce.Pre.Add(new FlatLossTerm(Math.Pow(R, bounces), "coating", "chirped mirror reflectance " + R.ToString("G5", CultureInfo.InvariantCulture) + "^" + bounces));
            // GDD ripple per bounce (amplitude, period in nm at the carrier or in THz), complementary pairs cancel
            double amp = Num(c, e, "rippleGddS2", 0) + Num(c, e, "rippleGddFs2", 0) * 1e-30;
            if (amp != 0)
            {
                double period = Num(c, e, "ripplePeriodRadPerS", double.NaN);
                if (double.IsNaN(period) && (e.Json.Has("ripplePeriodNm") || Find(c, e, "ripplePeriodNm") != null))
                {
                    double lam = 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / wr;
                    period = 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS * Num(c, e, "ripplePeriodNm", 0) * 1e-9 / (lam * lam);
                }
                if (double.IsNaN(period) && (e.Json.Has("ripplePeriodThz") || Find(c, e, "ripplePeriodThz") != null)) period = 2 * Math.PI * Num(c, e, "ripplePeriodThz", 0) * 1e12;
                if (double.IsNaN(period) || period <= 0) throw new JsonException("chirpedMirror ripple needs ripplePeriodNm, ripplePeriodThz or ripplePeriodRadPerS.");
                var rt = new Optics.GddRippleTerm(amp, period, Num(c, e, "ripplePhaseRad", 0), wr, bounces, Bool(c, e, "complementaryPairs", false));
                ce.Pre.Add(rt);
                c.Out.Provenance.Record("element:" + e.Id, "ripple", rt.Description, ModelSource.SystemData, "system file");
            }
        }

        private static void CompilePrism(Ctx c, SystemElement e, CompiledElement ce)
        {
            var glass = GetMaterial(c, Str(c, e, "material", null)); var med = GetMaterial(c, Str(c, e, "medium", "Air"));
            double aoi = Num(c, e, "aoiDeg", double.NaN) * Math.PI / 180, apex = Num(c, e, "apexDeg", double.NaN) * Math.PI / 180, path = Num(c, e, "pathM", 0);
            if (double.IsNaN(aoi) || double.IsNaN(apex)) throw new JsonException("prism '" + e.Id + "' needs apexDeg and aoiDeg.");
            double n1 = med.IndexAt(c.Omega0), n2 = glass.IndexAt(c.Omega0), t2 = Math.Asin(n1 * Math.Sin(aoi) / n2);
            double inner = t2 - Math.Sign(aoi == 0 ? 1 : aoi) * apex;
            if (Math.Abs(n2 * Math.Sin(inner) / n1) >= 1) throw new JsonException("prism '" + e.Id + "': total internal reflection at the exit face.");
            ce.LengthM = path; ce.TrackingIndex = n2;
            var basis = BasisTracker.FromPsi(Angle(c, e, "planeOfIncidence", Math.PI / 2));
            // the two faces (Engine/CompilerCoatedFace.cs): front tilted by aoiDeg, back by aoiDeg -/+ apexDeg (the wedge); "fresnel": false =
            // ideal faces; "faces" gives them coatings. Snell's law at the entrance uses the medium's index at the carrier, as before faces existed.
            var fs = ReadPrismFaces(c, e);
            double sg = Math.Sign(aoi == 0 ? 1 : aoi);
            fs.Inside = glass; fs.Outside = med; fs.OutsideIndex = _ => n1; fs.InsideIndex = glass.IndexAt; fs.Omega0 = c.Omega0;
            fs.FrontTiltRad = aoi; fs.BackTiltRad = aoi - sg * apex;
            ce.Faces = fs; ce.InsideMaterial = glass;
            if (fs.Front.Acts) ce.Pre.Add(new InterfaceTerm(ce.Label + " entrance", med, glass, fs.Front.Coating, "refract", _ => aoi, basis) { AngleResolved = c.Run.Physics.AngleResolvedCoatings } );
            if (fs.Front.Nonlinear) FaceNonlinear(c, e, ce, fs.Front, false, false, med, glass, aoi, basis, ce.Pre[ce.Pre.Count - 1], false);
            if (path > 0) ce.Pre.Add(new BulkTerm(glass, path));
            if (fs.Back.Acts) ce.Pre.Add(new InterfaceTerm(ce.Label + " exit", glass, med, fs.Back.Coating == null ? null : fs.Back.FromInside, "refract", w => Math.Asin(n1 * Math.Sin(aoi) / glass.IndexAt(w)) - sg * apex, basis) { AngleResolved = c.Run.Physics.AngleResolvedCoatings });
            if (fs.Back.Nonlinear) FaceNonlinear(c, e, ce, fs.Back, true, true, glass, med, inner, basis, ce.Pre[ce.Pre.Count - 1], false);
            if (fs.Front.Coating != null || fs.Back.Coating != null) ce.Notes.Add("prism faces: " + fs.Describe());
            ce.Notes.Add(string.Format(CultureInfo.InvariantCulture, "prism: internal angle {0:F3} deg, exit-face incidence {1:F3} deg, leaves at {2:F3} deg (signed)", t2 * 180 / Math.PI, inner * 180 / Math.PI, Math.Asin(n2 * Math.Sin(inner) / n1) * 180 / Math.PI));
        }

        private static void CompileMask(Ctx c, SystemElement e, CompiledElement ce)
        {
            string kind = Str(c, e, "kind", "").ToLowerInvariant();
            var m = new Optics.MaskElement
            {
                MaskKind = kind, ConeAngleRad = Num(c, e, "coneAngleRad", double.NaN), FocalLengthM = Num(c, e, "focalLengthM", double.NaN),
                DesignOmega = e.Json.Has("designWavelengthM") ? 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / Num(c, e, "designWavelengthM", 0) : c.Omega0,
                SlitWidthM = Num(c, e, "widthM", double.NaN), SlitSeparationM = Num(c, e, "separationM", 0), SlitHeightM = Num(c, e, "heightM", double.PositiveInfinity),
                SlitCount = (int)Num(c, e, "count", 2), Charge = (int)Num(c, e, "charge", 1), BinaryPhase = Bool(c, e, "binaryPhase", false),
                CenterX = Num(c, e, "decenterXM", 0), CenterY = Num(c, e, "decenterYM", 0)
            };
            switch (kind)
            {
                case "axicon": if (!(m.ConeAngleRad > 0)) throw new JsonException("mask '" + e.Id + "': an axicon needs coneAngleRad (the angle by which it deflects the beam)."); break;
                case "zoneplate": if (!(m.FocalLengthM > 0)) throw new JsonException("mask '" + e.Id + "': a zone plate needs focalLengthM."); break;
                case "vortex": break;
                case "slits": if (!(m.SlitWidthM > 0) || (m.SlitCount > 1 && !(m.SlitSeparationM > 0))) throw new JsonException("mask '" + e.Id + "': slits need widthM and, for more than one, separationM."); break;
                case "file":
                {
                    string file = Str(c, e, "file", null), dir = c.Sys.BaseDirectory ?? c.Run.BaseDirectory;
                    if (file != null && dir != null && !System.IO.Path.IsPathRooted(file)) file = System.IO.Path.Combine(dir, file);
                    m.Map = Transverse.TransverseMap.Load(file, null, "mask '" + e.Id + "'");
                    break;
                }
                default: throw new JsonException("mask '" + e.Id + "': kind must be \"axicon\", \"zonePlate\", \"vortex\", \"slits\" or \"file\".");
            }
            ce.Active = m;
            ce.Notes.Add("mask: acts on the carried transverse profile; the tracked Gaussian beam does not change");
        }

        private static void CompileAperture(Ctx c, SystemElement e, CompiledElement ce)
        {
            ce.Surface = new SurfaceInfo();
            var ap = new Lasers.ApertureElement
            {
                RadiusM = Num(c, e, "radiusM", double.NaN), SoftRadiusM = Num(c, e, "softRadiusM", double.NaN), SoftOrder = (int)Num(c, e, "order", 1),
                HalfX = Num(c, e, "halfWidthXM", double.NaN), HalfY = Num(c, e, "halfWidthYM", Num(c, e, "halfWidthXM", double.NaN)),
                CenterX = Num(c, e, "decenterXM", 0), CenterY = Num(c, e, "decenterYM", 0)
            };
            bool model = e.Json.Has("aperture") || Find(c, e, "aperture") != null;
            if (!model)
            {
                if (!double.IsNaN(ap.RadiusM)) e.Json.Set("semiDiameterM", ap.RadiusM);
                else if (!double.IsNaN(ap.HalfX)) e.Json.Set("aperture", new JsonObject().Set("kind", "rectangular").Set("halfWidthXM", ap.HalfX).Set("halfWidthYM", ap.HalfY));
                else if (!(ap.SoftRadiusM > 0)) throw new JsonException("aperture needs radiusM, halfWidthXM/halfWidthYM, softRadiusM, or an \"aperture\" model.");
            }
            int before = ce.Pre.Count;
            if (!(ap.SoftRadiusM > 0)) AddClip(c, e, ce);
            else
            {
                // soft aperture on a 1-D Gaussian beam (order 1): T = 1 / (1 + w^2 / a^2)
                double wx = Num(c, e, "beamRadiusXM", Num(c, e, "beamRadiusM", double.NaN));
                if (double.IsNaN(wx) && c.Track != null) wx = Math.Sqrt(c.Track.RadiusX * c.Track.RadiusY);
                if (!double.IsNaN(wx)) ce.Pre.Add(new FlatLossTerm(1 / (1 + wx * wx / (ap.SoftRadiusM * ap.SoftRadiusM)), "clip", ap.Description + " on w = " + (wx * 1e3).ToString("G4", CultureInfo.InvariantCulture) + " mm"));
            }
            if (model && double.IsNaN(ap.RadiusM) && double.IsNaN(ap.HalfX) && !(ap.SoftRadiusM > 0)) return;   // an aperture model: 1-D clip only
            ap.Fallback.AddRange(ce.Pre.Skip(before));
            ce.Pre.RemoveRange(before, ce.Pre.Count - before);
            ce.Active = ap;
        }

        // ================================================================================== grid + pulse

        /// <summary>True if the pulse has more than 1e-6 of its peak power in the outer 5 % of the time window.</summary>
        private static bool TouchesEdges(Pulses.PulseField p)
        {
            var pw = Results.PulseMetrics.TemporalPower(p);
            double pk = pw.Max(); int n = pw.Length, m = Math.Max(1, n / 20);
            for (int i = 0; i < m; i++) if (pw[i] > 1e-6 * pk || pw[n - 1 - i] > 1e-6 * pk) return true;
            return false;
        }

        /// <summary>Test switch (this thread): evaluate the group delays of all earlier elements again for every nonlinear element (the original
        /// quadratic loop) instead of once per element and frequency. The results are identical; the tests compare the two.</summary>
        [ThreadStatic] internal static bool LegacyGroupDelayLoop;
        /// <summary>Number of element group-delay evaluations made by the B-integral estimate on this thread (a test counter).</summary>
        [ThreadStatic] internal static long GroupDelayEvaluations;

        /// <summary>One element's group delay (s) at the frequencies of the provisional grid, evaluated once per frequency. A frequency at
        /// which the element threw is remembered as such and throws again, so the caller's NaN handling is unchanged.</summary>
        internal sealed class GroupDelayMemo
        {
            private readonly Func<double, double> _e;
            private readonly Dictionary<double, (double Value, bool Threw)> _cache = new Dictionary<double, (double, bool)>();
            internal GroupDelayMemo(Func<double, double> groupDelay) { _e = groupDelay; }
            internal double At(double omega)
            {
                if (!_cache.TryGetValue(omega, out var r))
                {
                    GroupDelayEvaluations++;
                    try { r = (_e(omega), false); } catch { r = (double.NaN, true); }
                    _cache[omega] = r;
                }
                if (r.Threw) throw new InvalidOperationException("group delay failed at this frequency");
                return r.Value;
            }
        }

        /// <summary>Estimated total B-integral (rad) of the enabled elements: at each nonlinear element the peak power of the provisional
        /// pulse after the group delays of the elements before it, times k0 n2 and the integral of 1/area over its length. Each element's
        /// group delay is evaluated once per frequency and reused by every later nonlinear element (the work grows with the number of
        /// elements, not with its square); <see cref="LegacyGroupDelayLoop"/> restores the original loop for comparison.</summary>
        internal static double EstimateBIntegral(PulseField p0, IList<CompiledElement> enabled, double k0)
        {
            double bEst = 0;
            var memos = LegacyGroupDelayLoop ? null : enabled.Select(e => new GroupDelayMemo(e.GroupDelayAt)).ToList();
            for (int ei = 0; ei < enabled.Count; ei++)
            {
                var x = enabled[ei];
                bool faceNl = x.FaceSegments.Any(f => f.Segment.BPerW(p0) > 0) || x.PassSegments.Any(f => f.Segment.BPerW(p0) > 0);
                var both = x.Active as BidirectionalElement;
                if (both != null && !both.IsNonlinear) both = null;
                if (!faceNl && both == null && (x.Nonlinear == null || x.Nonlinear.Medium.ReplaceKerr)) continue;
                IList<Func<double, double>> taus = memos != null
                    ? memos.Take(ei).Select(m => (Func<double, double>)m.At).ToList()
                    : enabled.Take(ei).Select(e => (Func<double, double>)(w => { GroupDelayEvaluations++; return e.GroupDelayAt(w); })).ToList();
                double pw = PeakPowerAfter(p0, taus);
                // a nonlinear coating (before its surface's reflection): k0 n2 Leff P / A at the carrier
                foreach (var f in x.FaceSegments) { double b = f.Segment.BPerW(p0); if (b > 0) bEst += b * pw; }
                foreach (var f in x.PassSegments) { double b = f.Segment.BPerW(p0); if (b > 0) bEst += b * Math.Max(1, f.Crossings) * pw; }
                if (both != null) bEst += k0 * both.N2 * pw * both.LengthM / both.EffectiveAreaM2;
                if (x.Nonlinear == null || x.Nonlinear.Medium.ReplaceKerr) continue;
                bEst += k0 * KerrPathEstimate(x.Nonlinear, pw, 200);
            }
            return bEst;
        }

        /// <summary>Integral of the built-in Kerr index change along a segment at peak power <paramref name="powerW"/> (m), for the grid planner:
        /// n2 I, or |n2 I + n4 I^2 + n6 I^3| (saturated: n2 I / (1 + I / I_sat)) with a higher-order law.</summary>
        internal static double KerrPathEstimate(NonlinearSegment s, double powerW, int slices)
        {
            var med = s.Medium;
            double inv = 0, sum = 0;
            for (int k = 0; k < slices; k++)
            {
                double dz = s.LengthM / slices, area = s.Beam.EffectiveArea(s.LengthM * (k + 0.5) / slices);
                inv += dz / area;
                if (med.HasHigherOrderKerr) sum += dz * Math.Abs(med.KerrIndexChange(powerW / area));
            }
            return med.HasHigherOrderKerr ? sum : med.N2 * powerW * inv;
        }

        /// <summary>Peak power of the provisional pulse after the group delays of the given elements (their spectral
        /// phase integrated from the carrier). Used only for the B-integral estimate of the grid planner.</summary>
        internal static double PeakPowerAfter(PulseField p0, IList<Func<double, double>> taus)
        {
            var tl = Results.PulseMetrics.TemporalPower(p0).Max();
            if (taus.Count == 0) return tl;
            var g = p0.Grid; int n = g.N, c0 = g.CarrierIndex;
            var om = g.OmegaAbsolute;
            var spec = new double[n]; double smax = 0;
            for (int i = 0; i < n; i++) { spec[i] = p0.Ax[i].Magnitude * p0.Ax[i].Magnitude + p0.Ay[i].Magnitude * p0.Ay[i].Magnitude; smax = Math.Max(smax, spec[i]); }
            Func<int, double> tau = i =>
            {
                if (spec[i] < 1e-8 * smax) return double.NaN;
                double t = 0;
                foreach (var f in taus) { double v; try { v = f(om[i]); } catch { return double.NaN; } if (double.IsNaN(v) || double.IsInfinity(v)) return double.NaN; t += v; }
                return t;
            };
            var phi = new double[n]; var tv = new double[n];
            for (int i = 0; i < n; i++) tv[i] = tau(i);
            double tc = double.IsNaN(tv[c0]) ? 0 : tv[c0];
            for (int i = c0 + 1; i < n; i++) { double a = double.IsNaN(tv[i - 1]) ? tc : tv[i - 1], b = double.IsNaN(tv[i]) ? a : tv[i]; phi[i] = phi[i - 1] + 0.5 * (a + b - 2 * tc) * g.DOmega; }
            for (int i = c0 - 1; i >= 0; i--) { double a = double.IsNaN(tv[i + 1]) ? tc : tv[i + 1], b = double.IsNaN(tv[i]) ? a : tv[i]; phi[i] = phi[i + 1] - 0.5 * (a + b - 2 * tc) * g.DOmega; }
            var ax = new Complex[n]; var ay = new Complex[n];
            for (int i = 0; i < n; i++) { var e = Complex.FromPolarCoordinates(1, phi[i]); ax[i] = p0.Ax[i] * e; ay[i] = p0.Ay[i] * e; }
            var tx = SpectralTransform.FreqToTime(ax); var ty = SpectralTransform.FreqToTime(ay);
            double pk = 0;
            for (int i = 0; i < n; i++) pk = Math.Max(pk, tx[i].Real * tx[i].Real + tx[i].Imaginary * tx[i].Imaginary + ty[i].Real * ty[i].Real + ty[i].Imaginary * ty[i].Imaginary);
            // same normalisation as TemporalPower (the phase keeps the energy); a pulse stretched beyond the provisional
            // window wraps around and beats with itself, which can only overestimate: capped at the transform limit
            double scale = tx.Sum(v => v.Real * v.Real + v.Imaginary * v.Imaginary) + ty.Sum(v => v.Real * v.Real + v.Imaginary * v.Imaginary);
            double e0 = Results.PulseMetrics.TemporalPower(p0).Sum();
            if (scale > 0 && e0 > 0) pk *= e0 / scale;
            return Math.Min(pk, Results.PulseMetrics.TransformLimitedPower(p0).Max() * 1.0001);
        }

        /// <summary>Element types of the first-party ao plugin, named in the unknown-element message when the plugin is missing.</summary>
        private static readonly string[] AoElementTypes = { "deformableMirror", "slm", "spectralShaper", "aopdf" };

        /// <summary>The error for an element type nobody registered: names the ao plugin for its four types, else lists the known types.</summary>
        public static string UnknownElementMessage(string type, string id)
        {
            if (type != null && AoElementTypes.Contains(type, StringComparer.OrdinalIgnoreCase))
                return "element '" + id + "' is a \"" + type + "\", which needs the ao plugin; " + Plugins.PluginManager.MissingPluginHint("ao") + " (the NativeAOT library has it only when compiled in).";
            return "unknown element type \"" + type + "\". Known types: " + string.Join(", ", ElementTypes.Concat(Plugins.PluginManager.ElementTypes)) + ".";
        }

        /// <summary>The largest vibrational Raman shift (rad/s) of a gas in the element (0 without one): the grid must span it around the carrier.</summary>
        internal static double VibrationalShiftRadPerS(CompiledElement x)
        {
            var med = x.Nonlinear?.Medium ?? (x.Active as Transverse.SpatialBulkElement)?.Medium;
            var r = RotationalRamanResponse.Unwrap(med?.Rotational);
            return r == null || !x.Enabled ? 0.0 : r.VibrationalOmegaRadPerS;
        }

        /// <summary>Delay room (s) the window needs for the satellites of <paramref name="elements"/>: the largest delay at
        /// which the satellites of all elements together can reach <paramref name="threshold"/> relative intensity.
        /// The satellites of successive elements combine (a ghost of a ghost); satellites that land at the same delay
        /// (identical plates) are summed coherently in amplitude, the worst case. Making room for every order of every
        /// element instead would grow the window linearly with the number of plates (20 plates with ghosts:
        /// nanoseconds) for satellites far below any measurable level.</summary>
        public static double SatelliteRoom(IEnumerable<CompiledElement> elements, double threshold, List<string> notes = null)
        {
            var groups = new List<List<(double DelayS, double Amp)>>();
            foreach (var e in elements)
            {
                List<(double, double)> gr;
                if (e.Satellites.Count > 0) gr = e.Satellites.Where(x => x.DelayS != 0 && x.Level > 0).Select(x => (Math.Abs(x.DelayS), Math.Sqrt(Math.Min(1, x.Level)))).ToList();
                else if (e.SatelliteDelayS != 0) gr = new List<(double, double)> { (Math.Abs(e.SatelliteDelayS), 1.0) };
                else continue;
                if (gr.Count > 0) groups.Add(gr);
            }
            if (groups.Count == 0) return 0;
            threshold = Math.Min(1, Math.Max(threshold, 1e-300));
            double ampThr = Math.Sqrt(threshold);
            double minDelay = groups.SelectMany(g => g).Min(x => x.DelayS);
            double bin = Math.Max(1e-16, 0.02 * minDelay);
            // worst-case growth of an amplitude through the remaining elements: prune what can never reach the threshold
            double growth = groups.Aggregate(1.0, (acc, g) => acc * (1 + g.Sum(x => x.Amp)));
            double prune = 1e-2 * ampThr / growth;
            // amplitude (upper bound) per delay bin: the generating function prod_e (1 + sum_k a_ek z^tau_ek)
            var dist = new Dictionary<long, double> { [0] = 1.0 };
            foreach (var g in groups)
            {
                var next = new Dictionary<long, double>(dist);
                foreach (var kv in dist)
                    foreach (var (d, a) in g)
                    {
                        double v = kv.Value * a;
                        if (v < prune) continue;
                        long key = kv.Key + (long)Math.Round(d / bin);
                        next.TryGetValue(key, out double old); next[key] = old + v;
                    }
                dist = next;
                if (dist.Count > 200000) { prune *= 10; dist = dist.Where(x => x.Key == 0 || x.Value >= prune).ToDictionary(x => x.Key, x => x.Value); }
            }
            double room = dist.Where(x => x.Value >= ampThr).Select(x => x.Key * bin).DefaultIfEmpty(0).Max();
            double all = groups.Sum(gr => gr.Max(x => x.DelayS));
            if (notes != null && all > room * 1.0001)
                notes.Add(string.Format(CultureInfo.InvariantCulture, "Satellites: the window makes room for {0:G4} ps of ghost/replica delay (satellites and their combinations down to {1:G2} relative intensity, grid.satelliteLevel); the longest delays of all {2} sources added up would need {3:G4} ps. Weaker satellites may wrap around the window.",
                    room * 1e12, threshold, groups.Count, all * 1e12));
            return room;
        }

        /// <summary>
        /// Which satellites (ghosts, echoes, replicas of elements) and pedestal replicas of the input pulse do not fit the
        /// window: for each one above <paramref name="level"/> (relative intensity) that lies beyond half the window minus the
        /// pulse extent, a sentence with its source, delay, level, energy and where it wraps to.
        /// </summary>
        private static List<string> WrapReport(Ctx c, double windowS, double pulseHalfExtentS, double pulseEnergyJ, double level)
        {
            var found = new List<(string What, double Delay, double Level)>();
            foreach (var e in c.Out.Elements.Where(x => x.Enabled))
            {
                int k = 0;
                foreach (var (d, lv) in e.Satellites) { k++; if (d != 0 && lv >= level) found.Add(("element '" + e.Id + "' satellite " + k, d, lv)); }
                if (e.Satellites.Count == 0 && e.SatelliteDelayS != 0) found.Add(("element '" + e.Id + "' satellite", e.SatelliteDelayS, 1.0));
            }
            foreach (var p in c.Run.Pulse.Pedestal)
            {
                string kind = p.GetString("kind", "").ToLowerInvariant();
                if (kind != "replica" && kind != "prepulse" && kind != "postpulse") continue;
                double d = p.GetDouble("delayS", 0); if (kind == "prepulse") d = -Math.Abs(d);
                double lv = p.GetDouble("relativeIntensity", p.GetDouble("relativeEnergy", 1.0));
                if (d != 0 && lv >= level) found.Add(("pedestal " + kind, d, lv));
            }
            var res = new List<string>();
            double half = 0.5 * windowS;
            foreach (var f in found.OrderByDescending(x => x.Level))
            {
                if (Math.Abs(f.Delay) + pulseHalfExtentS <= half) continue;
                double wrapped = ((f.Delay + half) % windowS + windowS) % windowS - half;
                if (res.Count >= 8) { res.Add("(more satellites wrap; the list is cut at 8)"); break; }
                res.Add(string.Format(CultureInfo.InvariantCulture,
                    "Window: {0} at {1:+0.###;-0.###} ps (relative intensity {2:G3} = {3:F1} dB, about {4:G3} J of {5:G3} J) does not fit the +-{6:G4} ps window and wraps around to {7:+0.###;-0.###} ps. Give grid.windowS >= {8:G4} ps, set grid.extendForSatellites, or use grid.tail.",
                    f.What, f.Delay * 1e12, f.Level, 10 * Math.Log10(Math.Max(f.Level, 1e-300)), f.Level * pulseEnergyJ, pulseEnergyJ, half * 1e12, wrapped * 1e12, 2 * 1.25 * (Math.Abs(f.Delay) + pulseHalfExtentS) * 1e12));
            }
            return res;
        }

        /// <summary>A beam spec with the compiler's defaults (a copy; the system's JSON stays as written); a "cellMode" beam takes the
        /// input pulse's peak power when it gives none, with a note.</summary>
        private static ModelSpec BeamSpec(Ctx c, ModelSpec s, Func<double> index = null)
        {
            return ModelSpec.WithGaussianBeamDefaults(s, c.Omega0, index, () => c.Out.InputPeakPowerW);
        }

        /// <summary>Peak power of the input pulse on a provisional grid (before the run's grid is planned).</summary>
        private static double PeakOfInput(Pulses.PulseSpec ps, GridSpec grid, double omega0)
        {
            if (ps.IsCw)
            {
                double win = double.IsNaN(grid.WindowS) ? Pulses.PulseSpec.CwWindowS : grid.WindowS;
                return Results.PulseMetrics.TemporalPower(ps.Build(GridPlanner.Create(64, win, omega0, false, out _), false)).Max();
            }
            return Results.PulseMetrics.TemporalPower(ProvisionalPulse(ps, grid, omega0, out _, out _, out _)).Max();
        }

        /// <summary>The input pulse on a grid that resolves its transform limit and holds its whole extent.</summary>
        private static PulseField ProvisionalPulse(Pulses.PulseSpec ps, GridSpec grid, double omega0, out double tl, out double window0, out int n0)
        {
            var prep = ps.Shape.Equals("spectrum", StringComparison.OrdinalIgnoreCase) ? ps.Prepared() : null;
            tl = ps.ResolveDurationS();
            if (double.IsNaN(tl))
            {
                // measured spectrum: transform-limit estimate from its width
                if (prep == null) throw new ModelException("pulse: shape \"spectrum\" needs a measured spectrum (pulse.spectrum).");
                var wl = prep.WavelengthsM; var I = prep.Intensity;
                double cc = PhysicalConstants.SpeedOfLightMPerS;
                var w = wl.Select(l => 2 * Math.PI * cc / l).ToArray();
                var ord = Enumerable.Range(0, w.Length).OrderBy(i => w[i]).ToArray();
                double fw = Results.PulseMetrics.Fwhm(ord.Select(i => w[i]).ToArray(), ord.Select(i => I[i] * wl[i] * wl[i]).ToArray());
                if (double.IsNaN(fw) || fw <= 0) fw = (w.Max() - w.Min()) / 3;
                tl = 0.441 * 2 * Math.PI / fw;
            }
            window0 = double.IsNaN(grid.WindowS) ? 30 * tl : grid.WindowS;
            // provisional grid: resolve the transform limit well
            double dt0 = Math.Min(window0 / grid.N, tl / 10);
            if (ps.SecondColour != null) dt0 = Math.Min(dt0, Math.PI / (1.5 * ps.SecondColourHalfBandRad(omega0, tl)));
            n0 = GridPlanner.NextPow2((long)Math.Ceiling(window0 / dt0));
            n0 = Math.Max(64, Math.Min(n0, grid.MaxN));
            var g0 = GridPlanner.Create(n0, window0, omega0, false, out _);
            var p0 = ps.Build(g0, false);
            // a chirped (or long, structured) input may not fit 30 transform limits: widen the provisional window
            // (same dt) until the pulse no longer reaches its edges, so the planner measures its true extent
            if (double.IsNaN(grid.WindowS))
            {
                for (int it = 0; it < 16 && TouchesEdges(p0) && n0 * 2 <= grid.MaxN; it++)
                {
                    window0 *= 2; n0 *= 2;
                    g0 = GridPlanner.Create(n0, window0, omega0, false, out _);
                    p0 = ps.Build(g0, false);
                }
            }
            return p0;
        }

        private static void BuildGridAndPulse(Ctx c)
        {
            var run = c.Run;
            var ps = run.Pulse;
            c.Out.Warnings.AddRange(ps.PedestalWarnings);
            if (ps.IsCw)
            {
                // one spectral bin: no pulse to fit, nothing to plan; the window only sets the energy (power x window)
                double win = double.IsNaN(run.Grid.WindowS) ? Pulses.PulseSpec.CwWindowS : run.Grid.WindowS;
                // a single line: the lattice is shifted so that a bin sits on the requested carrier (a pulse is built at the requested carrier as an offset of the snapped
                // lattice, a single line cannot be); carrier-resolved models need the snapped lattice and are reached with an explicit snapCarrier: true
                c.Out.Grid = GridPlanner.Create(64, win, c.Omega0, run.Grid.SnapCarrier && run.Grid.SnapCarrierGiven, out double wc);
                c.Out.Input = ps.Build(c.Out.Grid);
                c.Out.Notes.Add(string.Format(CultureInfo.InvariantCulture, "Cw source: {0:G4} W over a {1:G4} s window, one spectral bin at {2:F4} nm. Fluences are intensity x window.", c.Out.Input.TotalEnergyJ() / win, win, 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / wc * 1e9));
                return;
            }
            var prep = ps.Shape.Equals("spectrum", StringComparison.OrdinalIgnoreCase) ? ps.Prepared() : null;
            if (prep != null) { c.Out.Notes.AddRange(prep.Notes); c.Out.Warnings.AddRange(prep.Warnings); }
            var p0 = ProvisionalPulse(ps, run.Grid, c.Omega0, out double tl, out double window0, out int n0);

            var tau = c.Out.Elements.Where(x => x.Enabled).Select(x => x.ActiveGroupDelay == null ? (Func<double, double>)x.GroupDelayAt : w => x.GroupDelayAt(w) + x.ActiveGroupDelay(w)).ToList();
            // a segment that holds only a time-varying layer index (no Kerr, no carriers) is linear in the field: it does not make the run nonlinear
            bool anyNl = c.Out.Elements.Any(x => x.Nonlinear != null || x.Active is BidirectionalElement { IsNonlinear: true } || x.FaceSegments.Any(f => !f.Segment.TimeOnly && !f.Segment.ThermalOnly) || x.PassSegments.Count > 0);
            // spectral margin: nonlinear broadening scales with the B-integral (estimated from the input peak power)
            // the peak power at each nonlinear element follows the dispersion of the elements before it (a stretched pulse
            // in an amplifier has a much lower peak power than the input), so the B estimate applies their group delays
            double k0 = c.Omega0 / PhysicalConstants.SpeedOfLightMPerS;
            var enabled = c.Out.Elements.Where(x => x.Enabled).ToList();
            double bEst = EstimateBIntegral(p0, enabled, k0);
            c.Out.BIntegralEstimateRad = bEst;
            double margin = double.IsNaN(run.Grid.SpectralMargin) ? (anyNl ? Math.Max(3.0, 1.0 + bEst) : 1.3) : run.Grid.SpectralMargin;
            if (anyNl) c.Out.Notes.Add(string.Format(CultureInfo.InvariantCulture, "Estimated total B-integral (peak power after the dispersion before each element, no losses): {0:G3} rad; spectral margin {1:G3}.", bEst, margin));
            // a delayed response (Raman, orientational) keeps the index changed for its memory after the pulse; the window must hold it or it wraps around
            // (the material Raman kernel, a declared memoryS of a user time response; 1-D and spatial elements; GridPlanner.MediumMemoryS)
            double memoryS = 0; string memoryOwner = null;
            foreach (var x in enabled)
            {
                double m = GridPlanner.MediumMemoryS(x.Nonlinear?.Medium ?? (x.Active as Transverse.SpatialBulkElement)?.Medium);
                if (m > memoryS) { memoryS = m; memoryOwner = x.Id; }
            }
            if (memoryS > 5 * tl) c.Out.Notes.Add(string.Format(CultureInfo.InvariantCulture, "A delayed response in the system keeps the index changed for {0:G3} s after the pulse: the window is sized to hold it.", memoryS));
            // the vibrational Raman line of a gas sits far from the pump (H2: 125 THz): the grid must span the Stokes (and anti-Stokes) shift
            double vibShift = enabled.Select(x => VibrationalShiftRadPerS(x)).DefaultIfEmpty(0.0).Max();
            double minSpan = anyNl ? run.Grid.MinSpanFraction : 0.0;
            if (vibShift > 0) minSpan = Math.Max(minSpan, 1.25 * vibShift / c.Omega0);
            // a coating's second harmonic that propagates in the main field (chi2.secondHarmonic "mainField"): the grid must hold it at 2 omega0,
            // +- margin x its width (sqrt(2) x the fundamental's rms width)
            var mainChi2 = enabled.SelectMany(x => x.FaceSegments.Where(f => f.Segment.Chi2 != null && !f.Segment.Chi2.ByProduct).Select(f => (x.Id, f.Segment))).ToList();
            List<(double, double)> bands = null;
            if (mainChi2.Count > 0)
            {
                var sp = p0.SpectralIntensity(); var om = p0.Grid.OmegaAbsolute;
                double s0 = 0, s1 = 0, s2 = 0;
                for (int i = 0; i < sp.Length; i++) { double d = om[i] - c.Omega0; s0 += sp[i]; s1 += sp[i] * d; s2 += sp[i] * d * d; }
                double half = margin * Math.Sqrt(2) * Math.Sqrt(Math.Max(0, s2 / s0 - (s1 / s0) * (s1 / s0)));
                bands = new List<(double, double)> { (2 * c.Omega0 - half, 2 * c.Omega0 + half) };
            }
            double maxDt = Results.PulseMetrics.Fwhm(p0.Grid.Time, Results.PulseMetrics.TransformLimitedPower(p0)) / run.Grid.MinPointsPerFwhm;
            foreach (var b in c.Out.Elements.Where(x => x.Enabled).Select(x => x.Active).OfType<BidirectionalElement>())
                if (b.Counter != null) maxDt = Math.Min(maxDt, b.Counter.ResolveDurationS() / run.Grid.MinPointsPerFwhm);
            double secondHalfBand = ps.SecondColourHalfBandRad(c.Omega0, tl);
            if (secondHalfBand > 0) maxDt = Math.Min(maxDt, Math.PI / secondHalfBand);
            var plan = GridPlanner.Plan(p0, tau, margin, minSpan, window0, run.Grid.ExplicitResolution ? run.Grid.N : n0, run.Grid.MaxN, run.Grid.Auto || run.Grid.ExtendForSatellites, run.Grid.ExplicitResolution, maxDt,
                (run.Grid.TailEnabled ? 0.0 : SatelliteRoom(c.Out.Elements.Where(x => x.Enabled), run.Grid.SatelliteLevel, c.Out.Notes)) + run.Pulse.SatelliteHalfWindowS() + memoryS,
                c.Out.Elements.Where(x => x.Enabled).Sum(x => Math.Abs(x.ProgrammedGddS2)), bands);
            if (plan.BandRefusedN > 0)
                throw new ModelException(string.Format(CultureInfo.InvariantCulture, "Element '{0}' {1}.chi2: the second harmonic needs the grid to reach {2:G4} rad/s (N = {3}, above grid.maxN = {4}{5}); raise grid.maxN, or set chi2.secondHarmonic \"byproduct\"",
                    mainChi2[0].Id, mainChi2[0].Segment.KeyPath, plan.BandTopRad, plan.BandRefusedN, run.Grid.MaxN, run.Grid.Auto ? "" : "; grid.auto is false, so the given grid is kept"));
            if (run.Grid.TailEnabled) c.Out.Notes.Add("grid.tail: ghosts, echoes and other satellites are carried on the long tail grid; the main window is sized for the pulse only.");
            c.Out.GridPlan = plan;
            c.Out.Notes.AddRange(plan.Notes);
            c.Out.Warnings.AddRange(plan.Warnings);
            var memWarn = GridPlanner.MemoryWarning(memoryS, memoryOwner, plan, run.Grid.MaxN);
            if (memWarn != null) c.Out.Warnings.Add(memWarn);
            if (!run.Grid.TailEnabled)
            {
                var wraps = WrapReport(c, plan.WindowS, 5 * tl, p0.TotalEnergyJ(), run.Grid.SatelliteLevel);
                if (wraps.Count > 0)
                {
                    if (run.Grid.Strict) throw new JsonException("grid.strict: " + string.Join(" ", wraps));
                    c.Out.Warnings.AddRange(wraps);
                }
            }
            if (vibShift > 0)
            {
                double dtP = plan.N > 0 ? plan.WindowS / plan.N : window0 / (run.Grid.ExplicitResolution ? run.Grid.N : n0);
                double halfSpan = Math.PI / dtP;   // rad/s: the grid holds omega_0 +- halfSpan
                if (halfSpan < 1.05 * vibShift)
                {
                    string msg = string.Format(CultureInfo.InvariantCulture, "A gas vibrational Raman line in the system shifts the Stokes wave by {0:G4} THz, but the grid holds only +-{1:G4} THz around the carrier (dt = {2:G4} fs). The Stokes wave would alias. Use a time step below {3:G4} fs (grid.n larger or grid.windowS smaller, or raise grid.maxN) or switch the line off (vibrationalRaman: false).",
                        vibShift / (2 * Math.PI) * 1e-12, halfSpan / (2 * Math.PI) * 1e-12, dtP * 1e15, Math.PI / (1.05 * vibShift) * 1e15);
                    if (run.Grid.Strict) throw new JsonException("grid.strict: " + msg);
                    c.Out.Warnings.Add(msg);
                }
                else c.Out.Notes.Add(string.Format(CultureInfo.InvariantCulture, "Gas vibrational Raman line at {0:G4} THz: the grid spans +-{1:G4} THz around the carrier.", vibShift / (2 * Math.PI) * 1e-12, halfSpan / (2 * Math.PI) * 1e-12));
            }
            // with a second harmonic in the main field the carrier and the centre sit on the frequency lattice (the harmonic is then a whole-bin shift)
            var grid = GridPlanner.Create(plan.N, plan.WindowS, c.Omega0, run.Grid.SnapCarrier || mainChi2.Count > 0, out double w0s);
            if (mainChi2.Count > 0)
            {
                if (!double.IsNaN(plan.CenterRadPerS))
                {
                    grid = GridPlanner.Create(plan.N, plan.WindowS, plan.CenterRadPerS, true, out _).WithSecondBand(1.5 * c.Omega0, c.Omega0);
                    w0s = grid.CarrierOmega;
                }
                else grid.WithSecondBand(1.5 * c.Omega0);
            }
            if (w0s != c.Omega0)
                c.Out.Notes.Add(string.Format(CultureInfo.InvariantCulture, "Carrier snapped to the frequency grid: {0:F4} -> {1:F4} nm.",
                    2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / c.Omega0 * 1e9, 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / w0s * 1e9));
            grid.RequestedOmega = c.Omega0;
            if (secondHalfBand > 0 && Math.PI / grid.DTime < secondHalfBand * (1 - 1e-9))
                throw new ModelException(string.Format(CultureInfo.InvariantCulture, "pulse.secondColour: the grid holds +-{0:G4} THz around the carrier, but the second colour needs +-{1:G4} THz. Give a time step of at most {2:G4} fs (grid.n larger or grid.windowS smaller), or use grid.auto.",
                    Math.PI / grid.DTime / (2 * Math.PI) * 1e-12, secondHalfBand / (2 * Math.PI) * 1e-12, Math.PI / secondHalfBand * 1e15));
            c.Out.Grid = grid;
            c.Out.Input = ps.Build(grid, c.Out.Warnings);
            c.Out.Notes.Add("Input pulse: " + ps.Describe() + string.Format(CultureInfo.InvariantCulture, ", {0:G4} J", c.Out.Input.TotalEnergyJ()));
        }
    }

    /// <summary>Compiler helpers handed to element compilers living in other namespaces (crystals, gain media).</summary>
    public sealed class CompilerServices
    {
        internal CompilerServices() { }
        internal Func<string, Material> MaterialLookup;
        public SystemDescription System { get; internal set; }
        public RunSpec Run { get; internal set; }
        public ModelRegistry Registry { get; internal set; }
        public ProvenanceLog Provenance { get; internal set; }
        public double Omega0 { get; internal set; }
        internal Func<CompiledRun> CompiledFn;
        /// <summary>The input beam (see <see cref="CompiledRun.InputBeam"/>).</summary>
        public JsonObject InputBeam => CompiledFn().InputBeam;
        /// <summary>Peak power of the input pulse (W).</summary>
        public double InputPeakPowerW => CompiledFn().InputPeakPowerW;
        public List<string> Warnings { get; internal set; }
        public List<string> Notes { get; internal set; }
        /// <summary>Carrier arriving on an element's input port, from what feeds it (rad/s); NaN if that is not compiled yet.</summary>
        internal Func<string, string, double> FedCarrier;
        /// <summary>Lab tilt (rad, x) arriving on an input port, and on the element's main input.</summary>
        internal Func<string, string, double> FedTiltX;
        internal double TiltXRad;
        internal Func<SystemElement, string, double, double> NumFn;
        internal Func<SystemElement, string, string, string> StrFn;
        internal Func<SystemElement, string, OverrideRule> FindFn;
        public Material GetMaterial(string name) => MaterialLookup(name);
        internal Func<SystemElement, SpatialProperties> PropertiesFn;
        /// <summary>The element's position-dependent properties (indexProfile, absorptionProfile, n2Scale), or null.</summary>
        public SpatialProperties SpatialProperties(SystemElement e) => PropertiesFn(e);
        internal Func<SystemElement, string, double, ISpatialField> FieldFn;
        /// <summary>A position-dependent field key of the element (e.g. dopingProfile) with its replace, add and transform overrides; base
        /// <paramref name="neutral"/> when only add / transform rules give one; null when there is none.</summary>
        public ISpatialField Field(SystemElement e, string key, double neutral) => FieldFn(e, key, neutral);
        public double Num(SystemElement e, string key, double fallback) => NumFn(e, key, fallback);
        internal Func<JsonObject, string, bool, CompiledElement> CompileFn;
        /// <summary>Compile a nested element (e.g. inside an oscillator cavity); its id becomes "prefix.id".</summary>
        public CompiledElement CompileNested(JsonObject element, string prefix) => CompileFn(element, prefix, false);
        /// <summary>Compile a nested element on the current tracked beam (the resonator's probe beam).</summary>
        public CompiledElement CompileNestedOnBeam(JsonObject element, string prefix) => CompileFn(element, prefix, true);
        public string Str(SystemElement e, string key, string fallback) => StrFn(e, key, fallback);
        public OverrideRule Find(SystemElement e, string key) => FindFn(e, key);
        internal Func<double, IBeamModel> TrackedFn;
        internal Func<Optics.BeamState> TrackFn;
        internal Action<Optics.BeamState> SetTrackFn;
        /// <summary>Replace the tracked beam (the resonator's probe beam, then its eigenmode).</summary>
        public void SetTracked(Optics.BeamState b) => SetTrackFn(b);
        /// <summary>The tracked Gaussian beam at the entrance of the element being compiled, as a beam model in a medium of
        /// index n (z from the element start); null when beam tracking is off.</summary>
        public IBeamModel TrackedBeam(double n) => TrackedFn?.Invoke(n);
        /// <summary>The tracked beam state itself (null when tracking is off). Do not modify it.</summary>
        public Optics.BeamState Tracked => TrackFn?.Invoke();
    }

    /// <summary>Extra dispersion of air relative to vacuum, (n_air - 1) w L / c, for paths whose data were quoted
    /// relative to air (OpticStudio's convention).</summary>
    public sealed class AirExcessTerm : PhaseTerm
    {
        public override bool IsSmooth => true;
        private readonly Material _air; private readonly double _l;
        public AirExcessTerm(Material air, double lengthM) { _air = air; _l = lengthM; Mechanism = "dispersion"; }
        public override string Description => "air (absolute index), " + _l.ToString("G5", CultureInfo.InvariantCulture) + " m";
        protected override void Phase(double[] omega, double[] phi)
        {
            _air.Index.Evaluate(omega, phi);
            for (int i = 0; i < omega.Length; i++) phi[i] = (phi[i] - 1) * omega[i] * _l / PhysicalConstants.SpeedOfLightMPerS;
        }
    }

    /// <summary>Total integrated scatter of a rough surface (Davies/Bennett): reflection TIS = (4 pi sigma n1 cos(t1)/lambda)^2,
    /// transmission TIS = (2 pi sigma |n1 cos t1 - n2 cos t2| / lambda)^2; power transmission exp(-TIS).</summary>
    public sealed class ScatterTerm : PhaseTerm
    {
        public override bool IsSmooth => true;
        private readonly double _s; private readonly Material _a, _b; private readonly string _mode; private readonly Func<double, double> _aoi;
        public ScatterTerm(double sigma, Material before, Material after, string mode, Func<double, double> aoi) { _s = sigma; _a = before; _b = after; _mode = mode; _aoi = aoi; Mechanism = "scatter"; }
        /// <summary>Total integrated scatter of one surface: reflection (4 pi sigma n1 cos t1 / lambda)^2, refraction (2 pi sigma |n1 cos t1 - n2 cos t2| / lambda)^2.</summary>
        public static double Tis(double sigmaM, double lambdaM, double n1, double theta1, double n2, string mode)
        {
            if (mode == "refract")
            {
                double s2 = n1 * Math.Sin(theta1) / n2, c2 = s2 < 1 ? Math.Sqrt(1 - s2 * s2) : 0;
                return Math.Pow(2 * Math.PI * sigmaM * Math.Abs(n1 * Math.Cos(theta1) - n2 * c2) / lambdaM, 2);
            }
            return Math.Pow(4 * Math.PI * sigmaM * n1 * Math.Cos(theta1) / lambdaM, 2);
        }
        public override string Description => "surface scatter, sigma = " + (_s * 1e9).ToString("G3", CultureInfo.InvariantCulture) + " nm rms";
        protected override void Phase(double[] omega, double[] phi) { for (int i = 0; i < omega.Length; i++) phi[i] = 0; }
        protected override void Amplitude(double[] omega, double[] amp)
        {
            for (int i = 0; i < omega.Length; i++)
            {
                double w = omega[i]; if (w <= 0) { amp[i] = 0; continue; }
                double lam = 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / w;
                double n1 = _a.IndexAt(w), t1 = _aoi(w);
                double tis;
                if (_mode == "refract")
                {
                    double n2 = _b.IndexAt(w);
                    double s2 = n1 * Math.Sin(t1) / n2;
                    double c2 = s2 < 1 ? Math.Sqrt(1 - s2 * s2) : 0;
                    tis = Math.Pow(2 * Math.PI * _s * Math.Abs(n1 * Math.Cos(t1) - n2 * c2) / lam, 2);
                }
                else tis = Math.Pow(4 * Math.PI * _s * n1 * Math.Cos(t1) / lam, 2);
                amp[i] = Math.Exp(-0.5 * tis);
            }
        }
        public override double GroupDelayAt(double omega) => 0;
    }

    /// <summary>Polarisation-averaged version of a Jones term (physics.polarization = "scalar").</summary>
    public sealed class ScalarizedTerm : LinearTerm
    {
        private readonly LinearTerm _t;
        public ScalarizedTerm(LinearTerm t) { _t = t; Mechanism = t.Mechanism; }
        public LinearTerm Inner => _t;
        public override string Description => _t.Description + " [s/p averaged]";
        public override double GroupDelayAt(double omega) => _t.GroupDelayAt(omega);
        public override JonesSpectrum Evaluate(OmegaAxis axis)
        {
            var j = _t.Evaluate(axis);
            var h = new Complex[axis.N];
            for (int i = 0; i < axis.N; i++) { j.Get(i, out var a, out _, out _, out var d); h[i] = 0.5 * (a + d); }
            return JonesSpectrum.Scalar(h);
        }
        public override bool TryPhaseAmplitude(OmegaAxis axis, out double[] phX, out double[] ampX, out double[] phY, out double[] ampY)
        {
            var j = Evaluate(axis);
            phX = new double[axis.N]; ampX = new double[axis.N]; phY = null; ampY = null;
            double prev = 0;
            for (int i = 0; i < axis.N; i++)
            {
                ampX[i] = j.Xx[i].Magnitude;
                double p = j.Xx[i].Phase;
                if (i > 0) { double d = p - prev; d -= 2 * Math.PI * Math.Round(d / (2 * Math.PI)); phX[i] = phX[i - 1] + d; } else phX[i] = p;
                prev = p;
            }
            return true;
        }
    }
}
