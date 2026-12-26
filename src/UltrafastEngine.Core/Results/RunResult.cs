using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UltrafastEngine.Engine;
using UltrafastEngine.Instruments;
using UltrafastEngine.Numerics;
using UltrafastEngine.Physics;
using UltrafastEngine.Pulses;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Results
{
    /// <summary>
    /// Everything a run produced: input/output pulses, per-element records, probe snapshots, instrument
    /// outputs, provenance, notes and warnings. <see cref="SummaryJson"/> is the machine-readable summary;
    /// <see cref="Arrays"/> lists every numerical array; <see cref="WriteAll"/> writes summary.json,
    /// result.npz, provenance.json and CSV files.
    /// </summary>
    /// <summary>One validity finding of a run: which check (<see cref="Code"/>), where, the value and the threshold it crossed.</summary>
    public sealed class ValidityIssue
    {
        /// <summary>Check code: <c>zeroFrequency</c>, <c>criticalPower</c>, <c>windowEdge</c>, <c>kerrLensCollapse</c>, <c>lidt</c></summary>
        public string Code { get; set; }
        public string ElementId { get; set; }
        public double Value { get; set; }
        public double Threshold { get; set; }
        public string Message { get; set; }
        public JsonObject ToJson() => new JsonObject().Set("code", Code).Set("elementId", ElementId)
            .Set("value", double.IsNaN(Value) || double.IsInfinity(Value) ? double.NaN : Value).Set("threshold", Threshold).Set("message", Message);
    }

    /// <summary>Thrown after a run with validity findings when <c>physics.strictValidity</c> or <c>ULTRAFAST_STRICT_VALIDITY=1</c> is set;
    /// <see cref="Result"/> still holds the whole run.</summary>
    public sealed class ValidityException : Exception
    {
        public RunResult Result { get; }
        public ValidityException(RunResult r) : base("strict validity: the run is not valid -- " + string.Join(" | ", r.Warnings.Where(w => r.Validity.Any(v => w.StartsWith(v.Message, StringComparison.Ordinal))).Distinct())) { Result = r; }
    }

    public sealed class RunResult
    {
        public CompiledRun Compiled { get; set; }
        public PulseField Input { get; set; }
        public PulseField Output { get; set; }
        /// <summary>Branched systems: links, loops, virtual ports and the energy budget of the whole graph.</summary>
        public JsonObject Graph { get; set; }
        public List<ElementRecord> Records { get; } = new List<ElementRecord>();
        public List<ProbeSnapshot> Snapshots { get; } = new List<ProbeSnapshot>();
        /// <summary>Full pulses kept at "input", "end", and every element id (references, not copies).</summary>
        public Dictionary<string, PulseField> At { get; } = new Dictionary<string, PulseField>(StringComparer.OrdinalIgnoreCase);
        /// <summary>Element ids whose stored pulse lost its transverse profile (outputs.keepProfiles "used"), and each element's last summary, read before that.</summary>
        internal HashSet<string> ProfileDropped { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        internal Dictionary<string, PulseSummary> LastOut { get; } = new Dictionary<string, PulseSummary>(StringComparer.OrdinalIgnoreCase);
        /// <summary>The delayed-light ledger of the run (null without grid.tail) and the tail alone (on the long grid) at the
        /// probes, instrument locations and "end".</summary>
        public Engine.TailLedger TailLedger { get; set; }
        public Dictionary<string, PulseField> TailAt { get; } = new Dictionary<string, PulseField>(StringComparer.OrdinalIgnoreCase);
        /// <summary>The run-time Gaussian beam at the exit of each element that a kerrLens element before it (or itself) changed, by element id
        /// (Engine/CarriedBeam.cs); elements not listed have the compile-time tracked beam (<c>CompiledElement.BeamOut</c>).</summary>
        public Dictionary<string, Optics.BeamState> CarriedBeams { get; } = new Dictionary<string, Optics.BeamState>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The tracked beam at the exit of an element: the carried Kerr-lensed one if there is one, else <paramref name="compiled"/>.</summary>
        public Optics.BeamState TrackedBeamAt(string id, Optics.BeamState compiled) => id != null && CarriedBeams.TryGetValue(id, out var b) ? b : compiled;
        public List<InstrumentOutput> Instruments { get; } = new List<InstrumentOutput>();
        /// <summary>Instruments compared with recorded data ("measured" in the instrument spec): residuals, chi^2,
        /// rms error, scalar readings. docs/reference/measured-data.md.</summary>
        public List<Measured.Comparison> Comparisons { get; } = new List<Measured.Comparison>();
        /// <summary>Data that plugins attach to the result (e.g. the fitting plugin's comparisons and fit report),
        /// by key. Plugins add their summary sections and files through <see cref="Plugins.IResultExtension"/>.</summary>
        public Dictionary<string, object> Extensions { get; } = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        public List<string> Notes { get; } = new List<string>();
        public List<string> Warnings { get; } = new List<string>();
        /// <summary>Validity findings in machine-readable form (summary.json "validity"): one entry per element and check, with the
        /// value and the threshold it crossed. Every entry also has a human warning in <see cref="Warnings"/> (one per check, naming every
        /// element). <c>physics.strictValidity</c> or <c>ULTRAFAST_STRICT_VALIDITY=1</c> turns them into an error after the run.</summary>
        public List<ValidityIssue> Validity { get; } = new List<ValidityIssue>();

        /// <summary>Records a validity finding; the warning text is added once per check code (later elements are appended to it by
        /// <see cref="FinishValidity"/>), so a 46-pass cell gives one warning naming the passes, not 46 warnings or only the first.</summary>
        public void Flag(string code, string elementId, double value, double threshold, string warning)
        {
            Validity.Add(new ValidityIssue { Code = code, ElementId = elementId, Value = value, Threshold = threshold, Message = warning });
            if (Validity.Count(v => v.Code == code) == 1) Warnings.Add(warning);
        }

        /// <summary>Appends the other elements of each check to its warning ("also at: ..."), once, at the end of the run.</summary>
        public void FinishValidity()
        {
            foreach (var g in Validity.GroupBy(v => v.Code))
            {
                var ids = g.Select(v => v.ElementId).Where(i => i != null).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
                if (ids.Count < 2) continue;
                string first = g.First().Message;
                int k = Warnings.IndexOf(first);
                if (k < 0) continue;
                const int show = 12;
                string list = string.Join(", ", ids.Skip(1).Take(show)) + (ids.Count - 1 > show ? string.Format(CultureInfo.InvariantCulture, " and {0} more", ids.Count - 1 - show) : "");
                Warnings[k] = first + string.Format(CultureInfo.InvariantCulture, " The same check fired at {0} elements in all; also at: {1} (summary.json \"validity\" has each value).", ids.Count, list);
            }
        }

        /// <summary>Set when the run was below full fidelity: level, switches changed, indicators (summary.json "fidelityReport").</summary>
        public JsonObject FidelityReport { get; set; }
        public double ElapsedS { get; set; }
        /// <summary>Energy (J) and peak field (V/m) of the carried THz behind the last element (physics.carryThz); NaN: none.</summary>
        public double ThzEnergyJ { get; set; } = double.NaN;
        public double ThzPeakFieldVPerM { get; set; } = double.NaN;
        public double FinalArrivalS { get; set; }
        public DispersionPoint FinalSystem { get; set; }

        private static double R(double v) => double.IsNaN(v) || double.IsInfinity(v) ? double.NaN : v;

        private static JsonObject GridJson(FrequencyGrid g) => new JsonObject().Set("n", g.N).Set("dtS", g.DTime).Set("windowS", g.N * g.DTime).Set("omega0", g.OmegaCenter).Set("reportOmega0", g.ReportOmega)
            .Set("centerWavelengthM", 2 * Math.PI * PhysicalConstants.SpeedOfLightMPerS / g.OmegaCenter).Set("domega", g.DOmega);

        private static JsonObject SummaryOf(PulseSummary s) => new JsonObject()
            .Set("energyJ", R(s.EnergyJ)).Set("peakPowerW", R(s.PeakPowerW)).Set("fwhmS", R(s.FwhmS)).Set("rmsWidthS", R(s.RmsWidthS))
            .Set("transformLimitFwhmS", R(s.TransformLimitFwhmS)).Set("temporalStrehl", R(s.TemporalStrehl))
            .Set("spectralFwhmM", R(s.SpectralFwhmM)).Set("spectralRmsWidthM", R(s.SpectralRmsWidthM)).Set("centroidWavelengthM", R(s.CentroidWavelengthM)).Set("peakWavelengthM", R(s.PeakWavelengthM))
            .Set("timeBandwidthProduct", R(s.TimeBandwidthProduct)).Set("pulseGddS2", R(s.PulseGddS2)).Set("pulseTodS3", R(s.PulseTodS3))
            .Set("centroidTimeS", R(s.CentroidTimeS)).Set("edgeEnergyFraction", R(s.EdgeEnergyFraction))
            .Set("peakCount", s.PeakCount).Set("fwhmEnergyFraction", R(s.FwhmEnergyFraction))
            .Set("mainLobeFwhmS", R(s.MainLobeFwhmS)).Set("mainLobeEnergyFraction", R(s.MainLobeEnergyFraction)).Set("satellitePeakCount", s.SatellitePeakCount)
            .Set("stokes", JsonValue.FromArray(new[] { R(s.S1), R(s.S2), R(s.S3) })).Set("degreeOfPolarization", R(s.PolarizationDegree));

        /// <summary>"T = 93.20 %" for a loss, "gain x4.2e+03" when the output holds more than ten times the input energy (an amplifier; a percentage of a seed would read 19,847,939,989 %), "T unknown" when it is not a number.</summary>
        public static string TransmissionText(double ratio)
        {
            if (double.IsNaN(ratio) || double.IsInfinity(ratio)) return "T unknown";
            if (ratio > 10.0) return "gain x" + ratio.ToString("G4", System.Globalization.CultureInfo.InvariantCulture);
            return "T = " + ratio.ToString("P2", System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>The CPU FFT and CPU maths library the run used (null: the result was not made by a run).</summary>
        public string FftName { get; set; }
        public string CpuMathName { get; set; }

        public JsonObject SummaryJson()
        {
            var cr = Compiled;
            var g = cr.Grid;
            var inS = PulseMetrics.Summarize(Input);
            var outS = PulseMetrics.Summarize(Output);
            var o = new JsonObject()
                .Set("format", "ultrafast-result").Set("version", 1)
                .Set("engine", new JsonObject().Set("name", "UltrafastEngine").Set("version", EngineInfo.Version).Set("fft", FftName ?? Fft.Provider.Name).Set("cpuMath", CpuMathName ?? CpuMath.Current.Name))
                .Set("system", cr.System.Name).Set("run", cr.Run.Name)
                .Set("elapsedS", ElapsedS)
                .Set("grid", GridJson(g))
                .Set("outputGrid", GridJson(Output.Grid))
                .Set("input", SummaryOf(inS))
                .Set("output", SummaryOf(outS))
                .Set("totals", new JsonObject()
                    .Set("energyTransmission", inS.EnergyJ > 0 ? outS.EnergyJ / inS.EnergyJ : double.NaN)
                    .Set("arrivalTimeS", FinalArrivalS)
                    .Set("systemGroupDelayS", FinalSystem.GroupDelayS).Set("systemGddS2", FinalSystem.GddS2).Set("systemTodS3", FinalSystem.TodS3)
                    .Set("bIntegralRad", Records.Sum(r => r.BIntegralRad))
                    .Set("bIntegralPulseAveragedRad", R(Records.Where(r => r.BIntegralRad > 0).Sum(r => r.BIntegralPulseAveragedRad)))
                    .Set("bIntegralBeamAveragedRad", R(Records.Where(r => r.BIntegralRad > 0).Sum(r => r.BIntegralBeamAveragedRad)))
                    .Set("lengthM", Records.Sum(r => r.LengthM)));
            if (!double.IsNaN(ThzEnergyJ)) { var t = (JsonObject)o["totals"].AsObject(); t.Set("thzEnergyJ", ThzEnergyJ).Set("thzPeakFieldVPerM", ThzPeakFieldVPerM); }
            // loss budget by mechanism
            var mech = new JsonObject();
            foreach (var m in Records.SelectMany(r => r.LossJ.Keys).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x))
            {
                double j = Records.Sum(r => r.LossJ.TryGetValue(m, out var v) ? v : 0);
                mech.Set(m, new JsonObject().Set("energyJ", j).Set("fractionOfInput", inS.EnergyJ > 0 ? j / inS.EnergyJ : double.NaN));
            }
            if (TailLedger != null)
            {
                double eT = TailLedger.TailEnergyJ, eO = outS.EnergyJ;
                o.Set("tail", new JsonObject().Set("n", TailLedger.Long.N).Set("windowS", TailLedger.WindowS).Set("dtS", TailLedger.Long.DTime).Set("factor", TailLedger.Factor)
                    .Set("energyJ", eT).Set("fractionOfOutput", eT + eO > 0 ? eT / (eT + eO) : 0.0).Set("edgeEnergyFraction", TailLedger.TailEdgeEnergyFraction())
                    .Set("exactSteps", TailLedger.ExactSteps).Set("separateSteps", TailLedger.SeparateSteps));
            }
            o.Set("lossBudget", mech);
            o.Set("energyBudget", mech); // same table; negative entries are energy GAINED by the main beam (parametric gain, amplification)
            var els = new JsonArray();
            foreach (var r in Records)
            {
                var lj = new JsonObject(); foreach (var kv in r.LossJ) lj.Set(kv.Key, kv.Value);
                var eo = new JsonObject()
                    .Set("index", r.Index).Set("id", r.Id).Set("type", r.Type).Set("label", r.Label)
                    .Set("lengthM", r.LengthM).Set("cumulativeLengthM", r.CumulativeLengthM)
                    .Set("energyInJ", r.EnergyInJ).Set("energyOutJ", r.EnergyOutJ).Set("lossJ", lj)
                    .Set("arrivalTimeS", r.ArrivalS)
                    .Set("own", new JsonObject().Set("groupDelayS", R(r.Own.GroupDelayS)).Set("gddS2", R(r.Own.GddS2)).Set("todS3", R(r.Own.TodS3)))
                    .Set("system", new JsonObject().Set("groupDelayS", R(r.System.GroupDelayS)).Set("gddS2", R(r.System.GddS2)).Set("todS3", R(r.System.TodS3)))
                    .Set("bIntegralRad", r.BIntegralRad).Set("cumulativeBIntegralRad", r.CumulativeBIntegralRad)
                    .Set("bIntegralPulseAveragedRad", R(r.BIntegralPulseAveragedRad)).Set("bIntegralBeamAveragedRad", R(r.BIntegralBeamAveragedRad))
                    .Set("peakIntensityWPerM2", R(r.PeakIntensityWPerM2)).Set("peakFluenceJPerM2", R(r.PeakFluenceJPerM2))
                    .Set("lidtFluenceJPerM2", R(r.LidtFluenceJPerM2)).Set("lidtMargin", R(r.LidtMargin))
                    .Set("outsideDataFraction", R(r.OutsideDataFraction)).Set("criticalPowerRatio", R(r.CriticalPowerRatio))
                    .Set("pulse", SummaryOf(r.Out))
                    .Set("terms", JsonValue.FromArray(r.Terms));
                if (r.Steps != null)
                    eo.Set("solver", new JsonObject().Set("method", r.Steps.Method).Set("representation", r.Steps.Representation).Set("accepted", r.Steps.Accepted).Set("rejected", r.Steps.Rejected)
                        .Set("minStepM", R(r.Steps.MinStepM)).Set("maxStepM", R(r.Steps.MaxStepM)));
                if (!double.IsNaN(r.CarrierWavelengthM)) eo.Set("carrierWavelengthM", r.CarrierWavelengthM);
                if (!double.IsNaN(r.BeamRadiusXM)) eo.Set("beam", new JsonObject().Set("radiusXM", R(r.BeamRadiusXM)).Set("radiusYM", R(r.BeamRadiusYM)).Set("m2", R(r.BeamQualityM2)));
                if (r.Representation != null) eo.Set("representation", r.Representation);
                if (r.Values.Count > 0) { var vo = new JsonObject(); foreach (var kv in r.Values) vo.Set(kv.Key, R(kv.Value)); eo.Set("values", vo); }
                if (r.Byproducts.Count > 0)
                {
                    var bo = new JsonObject();
                    foreach (var kv in r.Byproducts) bo.Set(kv.Key, SummaryOf(kv.Value));
                    eo.Set("byproducts", bo);
                }
                if (r.Arrays.Count > 0) eo.Set("arrays", JsonValue.FromArray(r.Arrays.Select(a => a.Name)));
                if (r.Aux.Count > 0)
                {
                    var ao = new JsonObject();
                    foreach (var kv in r.Aux) ao.Set(kv.Key, kv.Value);
                    eo.Set("aux", ao);
                }
                if (r.Notes.Count > 0) eo.Set("notes", JsonValue.FromArray(r.Notes));
                els.Add(eo);
            }
            o.Set("elements", els);
            if (Graph != null) o.Set("graph", Graph);
            var ins = new JsonArray();
            foreach (var i in Instruments) ins.Add(i.ToJson());
            o.Set("instruments", ins);
            if (Comparisons.Count > 0)
            {
                o.Set("comparisons", new JsonArray(Comparisons.Select(c => (JsonValue)c.ToJson())));
                o.Set("measuredChi2", Comparisons.Sum(c => c.Chi2));
            }
            foreach (var ext in Plugins.PluginManager.Extensions) ext.ContributeSummary(this, o);
            o.Set("probes", JsonValue.FromArray(ProbeNames().Select(p => p.Name)));
            o.Set("arrays", new JsonArray(Arrays().Select(a => (JsonValue)new JsonObject().Set("name", a.Name).Set("shape", JsonValue.FromArray(a.Shape.Select(x => (double)x))).Set("unit", a.Unit).Set("description", a.Description))));
            o.Set("notes", JsonValue.FromArray(Notes));
            o.Set("warnings", JsonValue.FromArray(Warnings));
            o.Set("validity", new JsonArray(Validity.Select(v => (JsonValue)v.ToJson())));
            var gridSpatial = Records.Where(r => r.Values.ContainsKey("boundaryEnergyFraction")).ToList();
            if (gridSpatial.Count > 0)
            {
                // transverse grids: the element with the most energy at the grid edge, and the elements that were repeated on a wider grid
                var worst = gridSpatial.OrderByDescending(r => r.Values["boundaryEnergyFraction"]).First();
                o.Set("gridBoundary", new JsonObject().Set("worstElement", worst.Id).Set("worstEnergyFraction", worst.Values["boundaryEnergyFraction"])
                    .Set("flaggedElements", JsonValue.FromArray(Validity.Where(v => v.Code == "gridBoundary").Select(v => v.ElementId)))
                    .Set("widenedElements", JsonValue.FromArray(gridSpatial.Where(r => r.Values.TryGetValue("gridWidenings", out double w) && w > 0).Select(r => r.Id))));
            }
            if (FidelityReport != null) o.Set("fidelityReport", FidelityReport);
            o.Set("unverifiedInputs", Compiled?.Provenance?.UnverifiedInputsJson() ?? new JsonArray());
            return o;
        }

        private static NdArray A(string name, double[] d, string unit, string desc) => new NdArray(name, d) { Unit = unit, Description = desc };

        private List<NdArray> _arrays;

        /// <summary>All numerical outputs (built once, cached).</summary>
        public List<NdArray> Arrays()
        {
            if (_arrays != null) return _arrays;
            var list = new List<NdArray>();
            int max = Compiled.Run.Outputs.MaxPoints;
            void PulseArrays(string prefix, PulseField p)
            {
                var g = p.Grid;
                var pt = PulseMetrics.BeamPower(p);
                var sp = p.SpectralIntensity();
                var (tl, th) = max > 0 ? PulseMetrics.SupportRange(pt, 1e-9) : (0, g.N - 1);
                var (sl, sh) = max > 0 ? PulseMetrics.SupportRange(sp, 1e-9) : (0, g.N - 1);
                list.Add(A(prefix + "_time_s", Executor.Crop(g.Time, tl, th, max), "s", "co-moving time"));
                list.Add(A(prefix + "_power_w", Executor.CropMax(pt, tl, th, max), "W", "temporal power |Ax|^2+|Ay|^2, integrated over the beam"));
                var (px, py) = PulseMetrics.BeamPowerXy(p);
                list.Add(A(prefix + "_power_x_w", Executor.Crop(px, tl, th, max), "W", "x-polarised power"));
                list.Add(A(prefix + "_power_y_w", Executor.Crop(py, tl, th, max), "W", "y-polarised power"));
                list.Add(A(prefix + "_omega_rad_s", Executor.Crop(g.OmegaAbsolute, sl, sh, max), "rad/s", "absolute angular frequency"));
                var wl = g.WavelengthAxisM();
                list.Add(A(prefix + "_wavelength_m", Executor.Crop(wl, sl, sh, max), "m", "wavelength of each spectral sample"));
                list.Add(A(prefix + "_spectrum", Executor.CropMax(sp, sl, sh, max), "grid units", "|Ax|^2+|Ay|^2 of the spectral envelope in grid units (unnormalised DFT, not per unit omega): the energy is sum * dtS / N, the energy per unit angular frequency |A|^2 dtS^2 / (2 pi)"));
                list.Add(A(prefix + "_phase_x_rad", Executor.Crop(p.SpectralPhaseUnwrappedX(), sl, sh, max), "rad", "unwrapped spectral phase, x"));
                if (max <= 0)
                {
                    list.Add(A(prefix + "_ax_re", p.Ax.Select(c => c.Real).ToArray(), "sqrt(W) per bin", "spectral envelope Ax, real part, in grid order and grid units: the unnormalised DFT of the sqrt(W) envelope (a sum over time samples, no dt); times dtS it is the amplitude in sqrt(W) s"));
                    list.Add(A(prefix + "_ax_im", p.Ax.Select(c => c.Imaginary).ToArray(), "sqrt(W) per bin", "spectral envelope Ax, imaginary part (grid units, as ax_re)"));
                    list.Add(A(prefix + "_ay_re", p.Ay.Select(c => c.Real).ToArray(), "sqrt(W) per bin", "spectral envelope Ay, real part (grid units, as ax_re)"));
                    list.Add(A(prefix + "_ay_im", p.Ay.Select(c => c.Imaginary).ToArray(), "sqrt(W) per bin", "spectral envelope Ay, imaginary part (grid units, as ax_re)"));
                }
            }
            PulseArrays("input", Input);
            PulseArrays("output", Output);
            // element table
            var cols = ElementColumns();
            var tab = new double[Records.Count * cols.Length];
            for (int i = 0; i < Records.Count; i++) { var row = ElementRow(Records[i]); Array.Copy(row, 0, tab, i * cols.Length, cols.Length); }
            list.Add(new NdArray("elements", tab, Records.Count, cols.Length) { Unit = "mixed", Description = "per-element table; columns: " + string.Join(",", cols) });
            foreach (var (name, s) in ProbeNames())
            {
                string pf = "probe_" + name;
                list.Add(A(pf + "_time_s", s.TimeS, "s", "probe " + s.Id));
                list.Add(A(pf + "_power_w", s.PowerW, "W", "probe " + s.Id));
                list.Add(A(pf + "_wavelength_m", s.WavelengthM, "m", "probe " + s.Id));
                list.Add(A(pf + "_spectrum", s.SpectrumPerOmega, "grid units", "probe " + s.Id + ": |Ax|^2+|Ay|^2 in grid units (see output_spectrum)"));
                list.Add(A(pf + "_phase_x_rad", s.PhaseRad, "rad", "probe " + s.Id));
            }
            foreach (var i in Instruments) foreach (var a in i.Arrays) list.Add(a);
            foreach (var r in Records) foreach (var a in r.Arrays) list.Add(a);
            _arrays = list;
            return list;
        }

        /// <summary>The name each probe snapshot gets in the arrays and in <c>summary.probes</c>: the sanitised element id, or, when a probe saw
        /// more than one packet (a Branched system), <c>id_packet1</c>, <c>id_packet2</c>, ... in the order the packets arrived.</summary>
        public List<(string Name, ProbeSnapshot Snapshot)> ProbeNames()
        {
            var count = Snapshots.GroupBy(s => Sanitize(s.Id)).ToDictionary(g => g.Key, g => g.Count());
            var seen = new Dictionary<string, int>();
            var list = new List<(string, ProbeSnapshot)>();
            foreach (var s in Snapshots)
            {
                string n = Sanitize(s.Id);
                if (count[n] > 1) { seen.TryGetValue(n, out int k); seen[n] = ++k; n += "_packet" + k; }
                list.Add((n, s));
            }
            return list;
        }

        public static string Sanitize(string s) => new string(s.Select(ch => char.IsLetterOrDigit(ch) || ch == '_' ? ch : '_').ToArray());

        public static string[] ElementColumns() => new[]
        {
            "index", "cumulative_length_m", "energy_in_j", "energy_out_j", "transmission", "arrival_time_s",
            "own_gd_s", "own_gdd_s2", "own_tod_s3", "system_gd_s", "system_gdd_s2", "system_tod_s3",
            "peak_power_w", "fwhm_s", "rms_width_s", "tl_fwhm_s", "temporal_strehl", "spectral_fwhm_m", "centroid_wavelength_m",
            "pulse_gdd_s2", "b_integral_rad", "cumulative_b_rad", "peak_intensity_w_m2", "peak_fluence_j_m2", "lidt_margin",
            "edge_energy_fraction", "outside_data_fraction", "critical_power_ratio", "s1", "s2", "s3"
        };

        private static double[] ElementRow(ElementRecord r) => new[]
        {
            r.Index, r.CumulativeLengthM, r.EnergyInJ, r.EnergyOutJ, r.EnergyInJ > 0 ? r.EnergyOutJ / r.EnergyInJ : double.NaN, r.ArrivalS,
            r.Own.GroupDelayS, r.Own.GddS2, r.Own.TodS3, r.System.GroupDelayS, r.System.GddS2, r.System.TodS3,
            r.Out.PeakPowerW, r.Out.FwhmS, r.Out.RmsWidthS, r.Out.TransformLimitFwhmS, r.Out.TemporalStrehl, r.Out.SpectralFwhmM, r.Out.CentroidWavelengthM,
            r.Out.PulseGddS2, r.BIntegralRad, r.CumulativeBIntegralRad, r.PeakIntensityWPerM2, r.PeakFluenceJPerM2, r.LidtMargin,
            r.Out.EdgeEnergyFraction, r.OutsideDataFraction, r.CriticalPowerRatio, r.Out.S1, r.Out.S2, r.Out.S3
        };

        public NdArray GetArray(string name) => Arrays().FirstOrDefault(a => a.Name == name);

        // ------------------------------------------------------------------ writers
        public void WriteAll(string directory)
        {
            Directory.CreateDirectory(directory);
            var o = Compiled.Run.Outputs;
            if (o.Json)
            {
                File.WriteAllText(Path.Combine(directory, "summary.json"), SummaryJson().ToJson(true));
                File.WriteAllText(Path.Combine(directory, "provenance.json"), Compiled.Provenance.ToJson().ToJson(true));
            }
            if (o.Npz) NpzWriter.Write(Path.Combine(directory, "result.npz"), Arrays());
            foreach (var ext in Plugins.PluginManager.Extensions) ext.Write(this, directory);
            if (o.Csv) WriteCsv(directory);
        }

        public void WriteCsv(string directory)
        {
            var ci = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            var cols = ElementColumns();
            sb.Append("id,type,label,").Append(string.Join(",", cols)).Append(",losses\n");
            foreach (var r in Records)
            {
                sb.Append(Csv(r.Id)).Append(',').Append(Csv(r.Type)).Append(',').Append(Csv(r.Label)).Append(',');
                sb.Append(string.Join(",", ElementRow(r).Select(v => double.IsNaN(v) ? "" : v.ToString("G9", ci))));
                sb.Append(',').Append(Csv(string.Join("; ", r.LossJ.Select(kv => kv.Key + "=" + kv.Value.ToString("G4", ci)))));
                sb.Append('\n');
            }
            File.WriteAllText(Path.Combine(directory, "elements.csv"), sb.ToString());
            if (ReferenceEquals(Input.Grid, Output.Grid))
            {
                WriteTraceCsv(Path.Combine(directory, "spectrum.csv"), "wavelength_m", new[] { "input_spectrum", "output_spectrum" },
                    Input.Grid.WavelengthAxisM(), Input.SpectralIntensity(), Output.SpectralIntensity(), Input.SpectralPhaseUnwrappedX(), Output.SpectralPhaseUnwrappedX());
                WriteTraceCsv(Path.Combine(directory, "temporal.csv"), "time_s", new[] { "input_power_w", "output_power_w" },
                    Input.Grid.Time, PulseMetrics.BeamPower(Input), PulseMetrics.BeamPower(Output), null, null);
            }
            else
            {
                // input and output live on different grids (carrier change): one file each
                WriteTraceCsv(Path.Combine(directory, "spectrum_input.csv"), "wavelength_m", new[] { "input_spectrum" },
                    Input.Grid.WavelengthAxisM(), Input.SpectralIntensity(), null, Input.SpectralPhaseUnwrappedX(), null);
                WriteTraceCsv(Path.Combine(directory, "spectrum.csv"), "wavelength_m", new[] { "output_spectrum" },
                    Output.Grid.WavelengthAxisM(), Output.SpectralIntensity(), null, Output.SpectralPhaseUnwrappedX(), null);
                WriteTraceCsv(Path.Combine(directory, "temporal_input.csv"), "time_s", new[] { "input_power_w" },
                    Input.Grid.Time, PulseMetrics.BeamPower(Input), null, null, null);
                WriteTraceCsv(Path.Combine(directory, "temporal.csv"), "time_s", new[] { "output_power_w" },
                    Output.Grid.Time, PulseMetrics.BeamPower(Output), null, null, null);
            }
            foreach (var i in Instruments) i.WriteCsv(directory);
        }

        private void WriteTraceCsv(string path, string xName, string[] names, double[] x, double[] a, double[] b, double[] pa, double[] pb)
        {
            var ci = CultureInfo.InvariantCulture;
            int max = Compiled.Run.Outputs.MaxPoints;
            double amax = Math.Max(1e-300, a.Max()), bmax = b == null ? 1 : Math.Max(1e-300, b.Max());
            var both = new double[a.Length]; for (int i = 0; i < a.Length; i++) both[i] = a[i] / amax + (b == null ? 0 : b[i] / bmax);
            var (lo, hi) = PulseMetrics.SupportRange(both, 1e-9);
            var idx = Enumerable.Range(lo, hi - lo + 1).ToArray();
            if (max > 0 && idx.Length > max) idx = Enumerable.Range(0, max).Select(i => lo + (int)((long)i * (hi - lo) / (max - 1))).ToArray();
            var sb = new StringBuilder();
            sb.Append(xName).Append(',').Append(names[0]);
            if (b != null) sb.Append(',').Append(names[1]);
            if (pa != null) sb.Append(b != null ? ",input_phase_x_rad,output_phase_x_rad" : "," + names[0].Replace("_spectrum", "") + "_phase_x_rad");
            sb.Append('\n');
            foreach (int i in idx)
            {
                if (double.IsNaN(x[i])) continue;
                sb.Append(x[i].ToString("G10", ci)).Append(',').Append(a[i].ToString("G6", ci));
                if (b != null) sb.Append(',').Append(b[i].ToString("G6", ci));
                if (pa != null) { sb.Append(',').Append(pa[i].ToString("G8", ci)); if (pb != null) sb.Append(',').Append(pb[i].ToString("G8", ci)); }
                sb.Append('\n');
            }
            File.WriteAllText(path, sb.ToString());
        }

        internal static string Csv(string s) => s == null ? "" : (s.IndexOfAny(new[] { ',', '"', '\n' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s);
    }

    public static class EngineInfo
    {
        public const string Version = "1.0.0";
    }
}
