using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UltrafastEngine.Engine;
using UltrafastEngine.Materials;
using UltrafastEngine.Models;
using UltrafastEngine.Retrieval;
using UltrafastEngine.Serialization;
using UltrafastEngine.Specs;
using UltrafastEngine.Systems;

namespace UltrafastEngine
{
    /// <summary>
    /// JSON-in / JSON-out entry points shared by the CLI, the C API (uf_command) and the Python package: studies,
    /// pulse retrieval and the material library. A request is {"command": "...", ...}; the reply is a JSON object.
    /// </summary>
    public static class Commands
    {
        /// <param name="registry">Model functions for merit and constraint callbacks and for the runs of a study (null: the built-in models).</param>
        public static JsonObject Execute(JsonObject request, string baseDirectory = null, ModelRegistry registry = null)
        {
            string cmd = request.GetRequiredString("command", "request");
            switch (cmd.ToLowerInvariant())
            {
                case "study": return Study(request, baseDirectory, registry);
                case "evaluate": return Evaluate(request, baseDirectory, registry);
                case "retrieve": return Retrieve(request, baseDirectory);
                case "memory": return Memory(request, baseDirectory, registry);
                case "cellmode": return Lasers.CellModeSolver.Solve(request);
                case "materials.list": return MaterialsList();
                case "materials.show": return MaterialsShow(request.GetRequiredString("name", "materials.show"), baseDirectory);
                case "materials.import": return MaterialsImport(request, baseDirectory);
                case "devices": return Devices(request.GetBool("selftest", false), request.GetBool("benchmark", false), request.GetString("backend", null), request.GetInt("device", -1));
                case "compute.default":
                    if (request.Has("backend")) Numerics.ComputeBackends.DefaultName = request.GetString("backend", null);
                {
                    var notes = new List<string>();
                    if (request.Has("cpuMath")) { var n1 = Numerics.CpuMath.Select(request.GetString("cpuMath", "auto")); if (n1 != null) notes.Add(n1); }
                    if (request.Has("fft")) { var n2 = Numerics.FftProviders.Select(request.GetString("fft", "auto")); if (n2 != null) notes.Add(n2); }
                    var settings = new JsonObject().Set("backend", Numerics.ComputeBackends.DefaultName).Set("fft", Numerics.Fft.Provider.Name).Set("cpuMath", Numerics.CpuMath.Current.Name);
                    if (notes.Count > 0) settings.Set("warning", string.Join("; ", notes));
                    return settings;
                }
                default:
                {
                    Plugins.PluginManager.EnsureLoaded();
                    if (PluginHandlers.TryGetValue(cmd, out var handler)) return handler(request, baseDirectory);
                    var owner = Plugins.PluginManager.PluginOfCommand(cmd);
                    if (owner != null && !Plugins.PluginManager.Has(owner))
                        throw new JsonException("command \"" + cmd + "\" is provided by the " + owner + " plugin; " + Plugins.PluginManager.MissingPluginHint(owner) + ".");
                    throw new JsonException("unknown command \"" + cmd + "\" (study, evaluate, retrieve, memory, cellMode, materials.list, materials.show, materials.import, devices, compute.default"
                        + (PluginHandlers.Count > 0 ? ", " + string.Join(", ", PluginHandlers.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase)) : "") + ")");
                }
            }
        }

        private static readonly string[] CoreNames = { "study", "evaluate", "retrieve", "memory", "cellMode", "materials.list", "materials.show", "materials.import", "devices", "compute.default" };

        /// <summary>Every command name <see cref="Execute"/> accepts: the built-in ones and those the installed plugins registered (loads the plugins).</summary>
        public static IReadOnlyList<string> Names()
        {
            Plugins.PluginManager.EnsureLoaded();
            return CoreNames.Concat(PluginHandlers.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase)).ToArray();
        }

        /// <summary>JSON commands added by plugins (<c>PluginContext.RegisterJsonCommand</c>), e.g. the coatings plugin's "coatings.response".</summary>
        internal static readonly Dictionary<string, Func<JsonObject, string, JsonObject>> PluginHandlers =
            new Dictionary<string, Func<JsonObject, string, JsonObject>>(StringComparer.OrdinalIgnoreCase);

        // ------------------------------------------------------------------------------------------ devices

        /// <summary>
        /// {"command": "devices", "selftest": false, "benchmark": false, "backend": null, "device": -1}: the compute
        /// back-ends and their devices (the CPU first), the CPU FFT provider, the CPU maths library and the default back-end; with selftest,
        /// each device back-end (or only <paramref name="backend"/>) compares its device with the CPU on standard
        /// problems, and with benchmark also times both.
        /// </summary>
        public static JsonObject Devices(bool selftest = false, bool benchmark = false, string backend = null, int device = -1)
        {
            var res = new JsonObject();
            res.Set("defaultBackend", Numerics.ComputeBackends.DefaultName).Set("fft", Numerics.Fft.Provider.Name)
               .Set("cpuMath", Numerics.CpuMath.Current.Name).Set("cpuMathDescription", Numerics.CpuMath.Current.Description);
            var backs = new List<JsonValue>();
            foreach (var b in Numerics.ComputeBackends.Available.OrderBy(x => x.Name))
            {
                var o = new JsonObject().Set("name", b.Name).Set("description", b.Description);
                if (b is Numerics.IDeviceBackend d) o.Set("priority", d.Priority).Set("available", d.Unavailable == null).Set("unavailable", d.Unavailable ?? "");
                else o.Set("available", true);
                backs.Add(o);
            }
            res.Set("backends", new JsonArray(backs.ToArray()));
            res.Set("devices", new JsonArray(Numerics.ComputeBackends.AllDevices().Select(x => (JsonValue)x.ToJson()).ToArray()));
            if (selftest || benchmark)
            {
                var tests = new List<JsonValue>();
                foreach (var d in Numerics.ComputeBackends.Available.OfType<Numerics.IDeviceBackend>().OrderByDescending(x => x.Priority))
                {
                    if (backend != null && !string.Equals(backend, d.Name, StringComparison.OrdinalIgnoreCase)) continue;
                    if (d.Unavailable != null) { tests.Add(new JsonObject().Set("backend", d.Name).Set("passed", false).Set("skipped", true).Set("error", d.Unavailable)); continue; }
                    var devs = device >= 0 ? new[] { device } : d.Devices.Where(x => x.Usable || !x.DoublePrecision).Select(x => x.Index).ToArray();   // FP32-only devices self-test in single precision
                    foreach (var i in devs) tests.Add(d.SelfTest(i, benchmark));
                }
                res.Set("selftest", new JsonArray(tests.ToArray()));
            }
            return res;
        }

        private static string Abs(string p, string b) => p == null ? null : Path.IsPathRooted(p) || b == null ? p : Path.Combine(b, p);

        // ------------------------------------------------------------------------------------------ study

        /// <summary>{"command": "study", "system": path | object, "run": path | object, "study": {...} (or the study keys inline), "output": dir,
        /// "fidelity": "quick" | "standard" | "full" (optional: replaces the run's fidelity, for a run given as a file too)}</summary>
        /// <summary>
        /// {"command": "memory", "system": file | object, "run": file | object}: the memory one run is estimated to hold (Engine/MemoryEstimate.cs):
        /// {"estimate": {totalBytes, pulseBytes, profileBytes, workspaceBytes, tailBytes, ...}, "summary": "...", "availableBytes",
        /// "limitBytes", "exceedsLimit", "warning"}. The run is compiled (not executed); compute.memoryLimitBytes is reported, not enforced.
        /// </summary>
        public static JsonObject Memory(JsonObject r, string baseDirectory, ModelRegistry registry = null)
        {
            var sv = r["system"] ?? throw new JsonException("memory: \"system\" (file or object) is required");
            var rv = r["run"] ?? throw new JsonException("memory: \"run\" (file or object) is required");
            var sys = sv.Kind == JsonKind.String ? SystemDescription.Load(Abs(sv.AsString(), baseDirectory)) : SystemDescription.FromJson(sv.AsObject(), baseDirectory);
            RunSpec run;
            if (rv.Kind == JsonKind.String) run = RunSpec.Load(Abs(rv.AsString(), baseDirectory));
            else run = RunSpec.FromJson(rv.AsObject(), baseDirectory);
            long limit = run.MemoryLimitBytes;
            run.MemoryLimitBytes = 0;   // report, do not refuse
            var cr = Compiler.Compile(sys, run, registry);
            var m = cr.Memory;
            string msg = m.Check(limit, out bool isError);
            return new JsonObject().Set("estimate", m.ToJson()).Set("summary", m.Summary()).Set("totalBytes", (double)m.TotalBytes)
                .Set("availableBytes", (double)MemoryEstimate.AvailableBytes()).Set("limitBytes", (double)limit).Set("exceedsLimit", isError)
                .Set("warning", msg ?? "");
        }

        /// <summary>The study command. With "history": true an optimize study also returns "history": [{x, f, g, error}] in evaluation order.
        /// "progressCallback" names a model function called after every batch of an optimize study (variables evaluations, f, x);
        /// returning 0 stops it.</summary>
        public static JsonObject Study(JsonObject r, string baseDirectory, ModelRegistry registry = null)
        {
            var (sys, run, spec, studyWarnings) = ReadStudy(r, baseDirectory, "study");
            string progress = r.GetString("progressCallback", null);
            if (progress != null) spec.OnBatch = ProgressFunction(registry, progress);
            var res = Studies.Run(sys, run, spec, registry);
            res.Notes.InsertRange(0, studyWarnings);
            var outDir = r.GetString("output");
            if (outDir != null) res.Write(Abs(outDir, baseDirectory));
            var o = res.ToJson();
            if (r.GetBool("history", false))
            {
                var h = new JsonArray();
                foreach (var e in res.History)
                {
                    var j = new JsonObject().Set("x", JsonValue.FromArray(e.X)).Set("f", e.Result.F);
                    if (e.Result.G != null) j.Set("g", JsonValue.FromArray(e.Result.G));
                    if (e.Result.Error != null) j.Set("error", e.Result.Error);
                    h.Add(j);
                }
                o.Set("history", h);
            }
            return o;
        }

        private static (SystemDescription, RunSpec, StudySpec, List<string>) ReadStudy(JsonObject r, string baseDirectory, string command)
        {
            SystemDescription sys; RunSpec run;
            var sv = r["system"] ?? throw new JsonException(command + ": \"system\" (file or object) is required");
            var rv = r["run"] ?? throw new JsonException(command + ": \"run\" (file or object) is required");
            if (sv.Kind == JsonKind.String) sys = SystemDescription.Load(Abs(sv.AsString(), baseDirectory)); else sys = SystemDescription.FromJson(sv.AsObject(), baseDirectory);
            string fid = r.GetString("fidelity", null);
            if (rv.Kind == JsonKind.String)
            {
                string path = Abs(rv.AsString(), baseDirectory);
                if (fid == null) run = RunSpec.Load(path);
                else
                {
                    var ro = JsonValue.ParseFile(path).AsObject(); ro.Set("fidelity", fid);
                    run = RunSpec.FromJson(ro, Path.GetDirectoryName(Path.GetFullPath(path)));
                }
            }
            else
            {
                var ro = rv.AsObject();
                if (fid != null) { ro = JsonValue.Parse(ro.ToJson(false)).AsObject(); ro.Set("fidelity", fid); }
                run = RunSpec.FromJson(ro, baseDirectory);
            }
            var so = r.GetObject("study") ?? r;
            if (command == "evaluate" && !so.Has("mode"))
            {
                so = (JsonObject)JsonValue.Parse(so.ToJson(false));
                so.Set("mode", "optimize");
            }
            bool inline = r.GetObject("study") == null;
            var checkedKeys = so;
            if (!inline)
            {
                // the study schema describes a study file, which names its system and run: here they are keys of the request
                checkedKeys = (JsonObject)JsonValue.Parse(so.ToJson(false));
                foreach (var key in new[] { "system", "run" }) if (!checkedKeys.Has(key)) checkedKeys.Set(key, r[key]);
            }
            var studyWarnings = Schema.Validator.CheckStudy(checkedKeys, inline);
            if (studyWarnings.Count > 0 && Environment.GetEnvironmentVariable("ULTRAFAST_STRICT_OPTIONS") == "1") throw new JsonException(string.Join("\n", studyWarnings));
            var spec = StudySpec.FromJson(so);
            return (sys, run, spec, studyWarnings);
        }

        private static Func<int, double, double[], bool> ProgressFunction(ModelRegistry registry, string name)
        {
            if (registry == null || !registry.TryGetFunction(name, out var fn, out var flags))
                throw new JsonException("progressCallback: no model function named \"" + name + "\" is registered");
            return (n, f, x) =>
            {
                double v = ModelFunctions.Invoke(fn, flags, ModelCategory.Merit, OverrideMode.Replace, 1, null, null,
                    new Dictionary<string, double[]> { ["evaluations"] = new double[] { n }, ["f"] = new[] { f }, ["x"] = x }, null, "", registry.SignalValues).OutRe[0];
                return v != 0 && !ModelFunctions.IsNoValue(v);   // no value stops, as 0 does
            };
        }

        // ------------------------------------------------------------------------------------------ evaluate

        private static readonly ConcurrentDictionary<string, StudyEvaluator> Sessions = new ConcurrentDictionary<string, StudyEvaluator>();

        /// <summary>Drop the evaluate sessions opened with <paramref name="registry"/> (the C API calls this when a run is released, so that
        /// no session keeps callbacks of a released run).</summary>
        public static void DropSessions(ModelRegistry registry)
        {
            foreach (var kv in Sessions) if (registry != null && ReferenceEquals(kv.Value.Registry, registry)) Sessions.TryRemove(kv.Key, out _);
        }

        /// <summary>{"command": "evaluate", "system", "run", "study": {the keys of an optimize study}, "points": [[v1, ...], ...]}: the merit,
        /// the constraints and the outputs at the given points (parameter values in their own units), for an optimiser outside the engine
        /// (Engine/StudyEvaluation.cs). With "open": true the prepared study is kept and the reply names it ("session"); later requests are
        /// {"command": "evaluate", "session": id, "points": [...]}, and {"session": id, "close": true} releases it.</summary>
        public static JsonObject Evaluate(JsonObject r, string baseDirectory, ModelRegistry registry = null)
        {
            string id = r.GetString("session", null);
            if (id != null && r.GetBool("close", false)) return new JsonObject().Set("closed", Sessions.TryRemove(id, out _));
            StudyEvaluator ev;
            var notes = new List<string>();
            if (id != null)
            {
                if (!Sessions.TryGetValue(id, out ev)) throw new JsonException("evaluate: no session \"" + id + "\" (closed, or never opened)");
            }
            else
            {
                var (sys, run, spec, warnings) = ReadStudy(r, baseDirectory, "evaluate");
                ev = new StudyEvaluator(sys, run, spec, registry);
                notes.AddRange(warnings);
                if (r.GetBool("open", false)) Sessions[id = Guid.NewGuid().ToString("N")] = ev;
            }
            var points = new List<double[]>();
            foreach (var p in r.GetArray("points") ?? new JsonArray()) points.Add(p.AsArray().Select(v => v.AsDouble()).ToArray());
            var o = ev.Evaluate(points);
            notes.AddRange(ev.TakeNotes());
            o.Set("notes", JsonValue.FromArray(notes));
            if (id != null) o.Set("session", id);
            return o;
        }

        // ------------------------------------------------------------------------------------------ retrieval

        /// <summary>{"command": "retrieve", "method": "pcgpa" | "epie" | "dscan", "trace": path | {arrays}, "kind": "shg-frog",
        /// "fundamental": spectrum CSV (d-scan), "reference": spectrum CSV of the known XFROG gate, "material", "instrument": name of the trace in a results file, "options": {...}, "output": dir,
        /// "energyJ": for the pulse}</summary>
        private static TraceData LoadTrace(JsonObject r, string kind, string baseDirectory)
        {
            TraceData t;
            var tv = r["trace"] ?? throw new JsonException("retrieve: \"trace\" is required");
            if (tv.Kind == JsonKind.String) t = TraceData.Load(Abs(tv.AsString(), baseDirectory), kind, r.GetString("instrument", null));
            else
            {
                var tmp = Path.Combine(Path.GetTempPath(), "uf_trace_" + Guid.NewGuid().ToString("N") + ".json");
                File.WriteAllText(tmp, tv.ToJson(false));
                try { t = TraceData.Load(tmp, kind); } finally { File.Delete(tmp); }
            }
            if (kind != null) { t.Kind = kind; t.KindGiven = true; }
            var refCsv = r.GetString("reference");   // a measured XFROG reference: CSV of wavelength, intensity, optional phase
            if (refCsv != null) t.LoadReferenceCsv(Abs(refCsv, baseDirectory), r.GetString("wavelengthUnit", "nm"));
            return t;
        }

        /// <summary>{"command": "retrieve", "method": "multiFrog", "traces": [{"trace": path | {arrays}, "kind": "shg-frog", "pulse": "ref", "gate": "ref" (xfrog)}, ...],
        /// "options": {...}, "energyJ", "output": dir}: several traces sharing unknown pulses are retrieved together (docs/reference/retrieval.md).</summary>
        private static JsonObject RetrieveMulti(JsonObject r, string baseDirectory)
        {
            var list = r["traces"] ?? throw new JsonException("retrieve multiFrog: \"traces\" (a list of {trace, kind, pulse, gate}) is required");
            var terms = new List<MultiTraceTerm>();
            foreach (var tv in list.AsArray())
            {
                var e = tv.AsObject();
                string kind = e.GetString("kind", null);
                var t = LoadTrace(e, kind, baseDirectory);
                if (!t.KindGiven) throw new ArgumentException("retrieve multiFrog: every trace needs a \"kind\" (shg-frog, pg-frog, sd-frog, xfrog)");
                terms.Add(new MultiTraceTerm { Data = t, Test = e.GetString("pulse", null), Gate = e.GetString("gate", null) });
            }
            var res = MultiTraceRetrieval.Run(terms, r.GetObject("options"));
            var pulses = new JsonObject();
            foreach (var kv in res.Pulses)
            {
                var po = kv.Value.ToJson(); po.Set("pulse", kv.Value.ToPulseJson(r.GetDouble("energyJ", 1e-9)));
                pulses.Set(kv.Key, po);
            }
            var o = new JsonObject().Set("method", "multiFrog").Set("iterations", res.Iterations).Set("traceErrors", JsonValue.FromArray(res.TraceErrors))
                .Set("error", res.TraceErrors.Max()).Set("pulses", pulses).Set("notes", JsonValue.FromArray(res.Notes));
            var outDir = r.GetString("output");
            if (outDir != null)
            {
                var d = Abs(outDir, baseDirectory); Directory.CreateDirectory(d);
                foreach (var kv in res.Pulses) kv.Value.WriteSpectrumCsv(Path.Combine(d, "retrieved_spectrum_" + kv.Key + ".csv"));
                File.WriteAllText(Path.Combine(d, "retrieval.json"), o.ToJson(true));
            }
            return o;
        }

        public static JsonObject Retrieve(JsonObject r, string baseDirectory)
        {
            string method = r.GetString("method", "pcgpa");
            if (string.Equals(method, "gerchbergSaxton", StringComparison.OrdinalIgnoreCase) || method == "gs")
                return Retrieval.PhaseRetrieval.Command(r, Abs(r.GetString("trace"), baseDirectory), r.GetString("output") != null ? Abs(r.GetString("output"), baseDirectory) : null);
            if (string.Equals(method, "multiFrog", StringComparison.OrdinalIgnoreCase) || string.Equals(method, "doubleFrog", StringComparison.OrdinalIgnoreCase))
                return RetrieveMulti(r, baseDirectory);
            string kind = r.GetString("kind", method == "dscan" ? "dscan" : null);   // null: infer it from the data (see TraceData.KindGiven)
            var t = LoadTrace(r, kind, baseDirectory);
            if (r.Has("material")) t.Material = r.GetString("material");
            var fcsv = r.GetString("fundamental");
            if (fcsv != null)
            {
                Pulses.PulseSpec.LoadCsv(Abs(fcsv, baseDirectory), out var wl, out var inten, out _, r.GetString("wavelengthUnit", "nm"));
                t.FundamentalOmega = wl.Select(l => 2 * Math.PI * Numerics.PhysicalConstants.SpeedOfLightMPerS / l).ToArray();
                t.FundamentalIntensity = inten.Select((v, i) => v * wl[i] * wl[i]).ToArray();
            }
            var res = Retrievals.Run(method, t, r.GetObject("options"));
            var o = res.ToJson();
            o.Set("pulse", res.ToPulseJson(r.GetDouble("energyJ", 1e-9)));
            var outDir = r.GetString("output");
            if (outDir != null)
            {
                var d = Abs(outDir, baseDirectory); Directory.CreateDirectory(d);
                res.WriteSpectrumCsv(Path.Combine(d, "retrieved_spectrum.csv"));
                File.WriteAllText(Path.Combine(d, "retrieval.json"), o.ToJson(true));
                var arrays = new List<NdArray>
                {
                    new NdArray("time_s", res.Time), new NdArray("field_re", res.Field.Select(z => z.Real).ToArray()), new NdArray("field_im", res.Field.Select(z => z.Imaginary).ToArray()),
                    new NdArray("omega_rad_s", res.Omega), new NdArray("spectrum_re", res.Spectrum.Select(z => z.Real).ToArray()), new NdArray("spectrum_im", res.Spectrum.Select(z => z.Imaginary).ToArray()),
                    new NdArray("error_history", res.ErrorHistory ?? new double[0]),
                    new NdArray("measured_trace", t.Trace, t.RowCount, t.ColumnCount), new NdArray("retrieved_trace", res.RetrievedTrace, t.RowCount, t.ColumnCount),
                    new NdArray("rows", t.Rows), new NdArray("omega_columns_rad_s", t.Omega)
                };
                NpzWriter.Write(Path.Combine(d, "retrieval.npz"), arrays);
            }
            return o;
        }

        // ------------------------------------------------------------------------------------------ materials

        public static JsonObject MaterialsList()
        {
            var user = UserMaterialsFolder();
            var userPages = Directory.Exists(user) ? Directory.GetFiles(user, "*.yml").Select(Path.GetFileNameWithoutExtension).OrderBy(x => x).ToArray() : new string[0];
            return new JsonObject()
                .Set("builtIn", JsonValue.FromArray(MaterialLibrary.BuiltInNames))
                .Set("gases", JsonValue.FromArray(GasData.Table.Keys.Concat(new[] { "Air" })))
                .Set("molecularGases", JsonValue.FromArray(GasData.Table.Values.Where(g => g.Molecular).Select(g => g.Species)))
                .Set("birefringent", JsonValue.FromArray(Optics.BirefringentMaterials.Names))
                .Set("refractiveIndexInfoBundled", JsonValue.FromArray(RefractiveIndexInfoPage.Bundled))
                .Set("refractiveIndexInfoUser", JsonValue.FromArray(userPages))
                .Set("userFolder", user);
        }

        public static JsonObject MaterialsShow(string name, string baseDirectory)
        {
            var o = new JsonObject().Set("name", name);
            Material m = null;
            try { m = MaterialLibrary.BuiltIn(name); } catch (Models.ModelException) { }
            if (m == null)
            {
                var page = RefractiveIndexInfoPage.Load(name, baseDirectory);
                m = new Material { Name = name, Index = new RefractiveIndexInfoIndex(page) };
                o.Set("references", page.References).Set("comments", page.Comments);
            }
            o.Set("index", m.Index.Description).Set("n2", m.N2).Set("isGas", m.IsGas);
            if (m.Rotational != null) o.Set("rotationalRaman", m.Rotational.Description).Set("rotationalAdiabaticN2", m.Rotational.AdiabaticN2);
            var table = new JsonArray();
            foreach (var l in new[] { 400e-9, 515e-9, 800e-9, 1030e-9, 1550e-9, 2000e-9 })
            {
                double w = 2 * Math.PI * Numerics.PhysicalConstants.SpeedOfLightMPerS / l;
                double n = m.IndexAt(w), ng = m.GroupIndexAt(w);
                double gvd = new Physics.BulkTerm(m, 1.0).DispersionAt(w).GddS2;
                table.Add(new JsonObject().Set("wavelengthM", l).Set("n", n).Set("groupIndex", ng).Set("gvdFs2PerMm", gvd * 1e30 * 1e-3));
            }
            return o.Set("table", table);
        }

        /// <summary>The user material folder ($ULTRAFAST_HOME/materials, default ~/.ultrafast/materials): refractiveindex.info pages
        /// copied there by "ultrafast materials import" are found by name.</summary>
        public static string UserMaterialsFolder()
        {
            string home = Environment.GetEnvironmentVariable("ULTRAFAST_HOME");
            if (string.IsNullOrEmpty(home)) home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ultrafast");
            return Path.Combine(home, "materials");
        }

        /// <summary>{"command": "materials.import", "file": "page.yml", "name": "MyGlass"} -> copies the page into the user folder and
        /// returns the material definition to paste into a system file.</summary>
        public static JsonObject MaterialsImport(JsonObject r, string baseDirectory)
        {
            string file = Abs(r.GetRequiredString("file", "materials.import"), baseDirectory);
            var page = RefractiveIndexInfoPage.Parse(File.ReadAllText(file), Path.GetFileNameWithoutExtension(file));   // validates
            string name = r.GetString("name", Path.GetFileNameWithoutExtension(file));
            var dir = UserMaterialsFolder(); Directory.CreateDirectory(dir);
            string dest = Path.Combine(dir, name + ".yml");
            File.Copy(file, dest, true);
            var idx = new JsonObject().Set("kind", "refractiveindex").Set("page", name);
            var def = new JsonObject().Set("index", idx);
            var range = page.Range;
            return new JsonObject().Set("name", name).Set("copiedTo", dest).Set("material", def)
                .Set("wavelengthRangeUm", range != null ? JsonValue.FromArray(range) : JsonValue.Null).Set("isGas", page.IsGas).Set("hasK", page.HasK).Set("references", page.References);
        }
    }
}
