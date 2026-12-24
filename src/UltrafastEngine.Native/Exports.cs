using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using UltrafastEngine.Engine;
using UltrafastEngine.Instruments;
using UltrafastEngine.Materials;
using UltrafastEngine.Models;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Specs;
using UltrafastEngine.Systems;

namespace UltrafastEngine.Native
{
    /// <summary>Layout-compatible with uf_response_ctx in include/ultrafast.h.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct UfResponseCtx
    {
        public int N;
        public double* T, TLab;
        public double TArrival, Z, Length;
        public double* Intensity, IntensityX, IntensityY, InstantIntensity, Field;
        public double Omega0, Area;
        public int CarrierResolved;
        public byte* ElementId;
        public double X, Y;
        public int Spatial;
    }

    /// <summary>Layout-compatible with uf_element_ctx in include/ultrafast.h.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct UfElementCtx
    {
        public int N;
        public double* Omega, T;
        public double Omega0, Dt;
        public double* AxRe, AxIm, AyRe, AyIm;
        public double Arrival;
        public byte* ElementId, ParamsJson;
        public int IsProbe;
    }

    /// <summary>Layout-compatible with uf_model_ctx in include/ultrafast.h (fields are only ever appended).</summary>
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct UfModelCtx
    {
        public int N;
        public double* BaseRe, BaseIm;
        public int NVars;
        public byte** Names;
        public double** Values;
        public int* Lengths;
        public int Category;
        public byte* ElementId;
        public int Layer, Pass;
        public byte* ParamsJson;
        public int Mode, Flags;
    }

    /// <summary>Layout-compatible with uf_population_ctx in include/ultrafast.h (fields are only ever appended).</summary>
    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct UfPopulationCtx
    {
        public int N;
        public int NVars;
        public byte** Names;
        public double** Values;
        public int* Lengths;
        public int NStates;
        public byte** StateNames;
        public double* InitialM3;
        public double** States;
        public double* Dn, Dk, Absorbed, Emitted;
        public byte* ElementId, ParamsJson;
        public int Pass;
    }

    internal sealed class CallbackException : UserCallbackException
    {
        public CallbackException(string m) : base(m) { }
    }

    internal sealed unsafe class NativeRun
    {
        public SystemDescription System;
        public RunSpec Spec;
        public ModelRegistry Registry;
        public delegate* unmanaged[Cdecl]<IntPtr, byte*, int, int, double, int> Progress;
        public IntPtr ProgressUser;
    }

    /// <summary>
    /// The C API. Each method is an [UnmanagedCallersOnly] export: with NativeAOT these become plain C symbols
    /// of ultrafast.dll / libultrafast.so; in a hosted build they are retrieved as function pointers through
    /// hostfxr (this is what the Python package does in development mode). See include/ultrafast.h.
    /// </summary>
    /// <summary>Registers the compiled-in plugins when the library loads.</summary>
    internal static class NativeInit
    {
#pragma warning disable CA2255 // a library-load hook is exactly what this is
        [System.Runtime.CompilerServices.ModuleInitializer]
#pragma warning restore CA2255
        internal static void Init()
        {
#if UF_WITH_GPU
            UltrafastEngine.Plugins.Gpu.GpuPlugin.RegisterStatic();
#endif
#if UF_WITH_HITRAN
            UltrafastEngine.Plugins.Hitran.HitranPlugin.RegisterStatic();
#endif
#if UF_WITH_AO
            UltrafastEngine.Plugins.Ao.AoPlugin.RegisterStatic();
#endif
#if UF_WITH_COATINGS
            UltrafastEngine.Plugins.Coatings.CoatingsPlugin.RegisterStatic();
#endif
#if UF_WITH_FITTING
            UltrafastEngine.Plugins.Fitting.FittingPlugin.RegisterStatic();
#endif
        }
    }

    public static unsafe class Exports
    {
        public const int OK = 0, E_ARGUMENT = -1, E_PARSE = -2, E_MODEL = -3, E_RUN = -4, E_NOT_FOUND = -5, E_CALLBACK = -6, E_CANCELLED = -7, E_BUFFER = -8, E_INTERNAL = -99;

        [ThreadStatic] private static IntPtr _lastError;
        private static IntPtr _version;

        // ------------------------------------------------------------------ helpers
        private static void SetError(string msg)
        {
            if (_lastError != IntPtr.Zero) Marshal.FreeCoTaskMem(_lastError);
            _lastError = msg == null ? IntPtr.Zero : Marshal.StringToCoTaskMemUTF8(msg);
        }

        private static int Fail(Exception ex)
        {
            SetError(ex.Message);
            switch (ex)
            {
                case UserCallbackException _: return E_CALLBACK;
                case AggregateException ae when ae.InnerExceptions.Count > 0: return Fail(ae.Flatten().InnerExceptions[0]);
                case OperationCanceledException _: return E_CANCELLED;
                case JsonException _: case FormatException _: return E_PARSE;
                case ModelException _: return E_MODEL;
                case FileNotFoundException _: case DirectoryNotFoundException _: case KeyNotFoundException _: return E_NOT_FOUND;
                case ArgumentException _: return E_ARGUMENT;
                case System.Reflection.TargetInvocationException tie when tie.InnerException != null: return Fail(tie.InnerException);
                default: return E_RUN;
            }
        }

        private static string Str(byte* p) => p == null ? null : Marshal.PtrToStringUTF8((IntPtr)p);
        private static byte* OutStr(string s) => (byte*)Marshal.StringToCoTaskMemUTF8(s ?? "");
        private static IntPtr NewHandle(object o) => GCHandle.ToIntPtr(GCHandle.Alloc(o));
        private static T Get<T>(IntPtr h) where T : class
        {
            if (h == IntPtr.Zero) throw new ArgumentException("null handle");
            var o = GCHandle.FromIntPtr(h).Target as T;
            if (o == null) throw new ArgumentException("handle is not a " + typeof(T).Name);
            return o;
        }

        private static int Ok() { SetError(null); return OK; }

        // ------------------------------------------------------------------ library
        [UnmanagedCallersOnly(EntryPoint = "uf_version", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static byte* Version()
        {
            if (_version == IntPtr.Zero) _version = Marshal.StringToCoTaskMemUTF8(EngineInfo.Version);
            return (byte*)_version;
        }

        [UnmanagedCallersOnly(EntryPoint = "uf_last_error", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static byte* LastError() => (byte*)_lastError;

        [UnmanagedCallersOnly(EntryPoint = "uf_free", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static void Free(IntPtr p) { if (p != IntPtr.Zero) Marshal.FreeCoTaskMem(p); }

        [UnmanagedCallersOnly(EntryPoint = "uf_release", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static void Release(IntPtr h)
        {
            if (h == IntPtr.Zero) return;
            var g = GCHandle.FromIntPtr(h);
            if (g.Target is NativeRun r) UltrafastEngine.Commands.DropSessions(r.Registry);
            g.Free();
        }

        [UnmanagedCallersOnly(EntryPoint = "uf_capabilities", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int Capabilities(byte** json)
        {
            try
            {
                if (json == null) throw new ArgumentException("json_out is null");
                var reg = ModelRegistry.CreateDefault();
                var o = new JsonObject().Set("version", EngineInfo.Version).Set("models", reg.Describe())
                    .Set("elementTypes", JsonValue.FromArray(Compiler.ElementTypes.Concat(UltrafastEngine.Plugins.PluginManager.ElementTypes)))
                    .Set("materials", JsonValue.FromArray(MaterialLibrary.BuiltInNames))
                    .Set("instruments", JsonValue.FromArray(InstrumentFactory.Known))
                    .Set("crystals", JsonValue.FromArray(Crystals.CrystalLibrary.Names))
                    .Set("fft", Numerics.Fft.Provider.Name)
                    .Set("cpuMath", Numerics.CpuMath.Current.Name);
                *json = OutStr(o.ToJson(true));
                return Ok();
            }
            catch (Exception ex) { return Fail(ex); }
        }

        /// <summary>JSON command (studies, retrieval, materials): {"command": "study" | "retrieve" | "materials.list" | ...}.</summary>
        [UnmanagedCallersOnly(EntryPoint = "uf_command", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int Command(byte* request, byte** json)
        {
            try
            {
                if (json == null) throw new ArgumentException("result_json_out is null");
                var req = JsonValue.Parse(Str(request) ?? throw new ArgumentException("request_json is null")).AsObject();
                *json = OutStr(UltrafastEngine.Commands.Execute(req, req.GetString("baseDirectory")).ToJson(false));
                return Ok();
            }
            catch (Exception ex) { return Fail(ex); }
        }

        /// <summary>uf_command with the model functions registered on a run (uf_register_model_callback): merit and constraint callbacks of
        /// an optimize study or of "evaluate", and "@name" models of the study's runs. The request names its own system and run.</summary>
        [UnmanagedCallersOnly(EntryPoint = "uf_run_command", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int RunCommand(IntPtr run, byte* request, byte** json)
        {
            try
            {
                if (json == null) throw new ArgumentException("result_json_out is null");
                var r = Get<NativeRun>(run);
                var req = JsonValue.Parse(Str(request) ?? throw new ArgumentException("request_json is null")).AsObject();
                *json = OutStr(UltrafastEngine.Commands.Execute(req, req.GetString("baseDirectory"), r.Registry).ToJson(false));
                return Ok();
            }
            catch (Exception ex) { return Fail(ex); }
        }

        /// <summary>Compute back-ends and devices as JSON; options_json (may be null) as the "devices" command:
        /// {"selftest": bool, "benchmark": bool, "backend": name, "device": index}.</summary>
        [UnmanagedCallersOnly(EntryPoint = "uf_devices_json", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int DevicesJson(byte* options, byte** json)
        {
            try
            {
                if (json == null) throw new ArgumentException("json_out is null");
                var o = options == null ? new JsonObject() : JsonValue.Parse(Str(options)).AsObject();
                *json = OutStr(UltrafastEngine.Commands.Devices(o.GetBool("selftest", false), o.GetBool("benchmark", false), o.GetString("backend", null), o.GetInt("device", -1)).ToJson(true));
                return Ok();
            }
            catch (Exception ex) { return Fail(ex); }
        }

        /// <summary>Back-end for runs whose spec names none ("cpu", "auto", "cuda", "opencl", "metal"; null or "" restores
        /// ULTRAFAST_BACKEND / cpu). Unknown names fail with E_ARGUMENT.</summary>
        [UnmanagedCallersOnly(EntryPoint = "uf_set_default_backend", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int SetDefaultBackend(byte* name)
        {
            try
            {
                var n = Str(name);
                if (!string.IsNullOrEmpty(n) && Numerics.ComputeBackends.Get(n) == null)
                    throw new ArgumentException("unknown compute back-end \"" + n + "\" (installed: " + string.Join(", ", Numerics.ComputeBackends.Available.Select(b => b.Name)) + ")");
                Numerics.ComputeBackends.DefaultName = n;
                return Ok();
            }
            catch (Exception ex) { return Fail(ex); }
        }

        [UnmanagedCallersOnly(EntryPoint = "uf_crystal_phase_match", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int CrystalPhaseMatch(byte* request, byte** json)
        {
            try
            {
                if (json == null) throw new ArgumentException("result_json_out is null");
                var req = JsonValue.Parse(Str(request) ?? throw new ArgumentException("request_json is null")).AsObject();
                *json = OutStr(Crystals.PhaseMatchCalculator.Solve(req).ToJson(true));
                return Ok();
            }
            catch (Exception ex) { return Fail(ex); }
        }

        [UnmanagedCallersOnly(EntryPoint = "uf_pulse_calc", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int PulseCalc(byte* request, byte** json)
        {
            try
            {
                if (json == null) throw new ArgumentException("result_json_out is null");
                var req = JsonValue.Parse(Str(request) ?? throw new ArgumentException("request_json is null")).AsObject();
                *json = OutStr(Pulses.PulseCalculator.Solve(req).ToJson(true));
                return Ok();
            }
            catch (Exception ex) { return Fail(ex); }
        }

        // ------------------------------------------------------------------ systems
        [UnmanagedCallersOnly(EntryPoint = "uf_system_load_file", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int SystemLoadFile(byte* path, IntPtr* outH)
        {
            try
            {
                if (outH == null) throw new ArgumentException("out is null");
                *outH = NewHandle(SystemDescription.Load(Str(path) ?? throw new ArgumentException("path is null")));
                return Ok();
            }
            catch (Exception ex) { return Fail(ex); }
        }

        [UnmanagedCallersOnly(EntryPoint = "uf_system_load_json", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int SystemLoadJson(byte* json, IntPtr* outH)
        {
            try
            {
                if (outH == null) throw new ArgumentException("out is null");
                *outH = NewHandle(SystemDescription.Parse(Str(json) ?? throw new ArgumentException("json is null"), Directory.GetCurrentDirectory()));
                return Ok();
            }
            catch (Exception ex) { return Fail(ex); }
        }

        [UnmanagedCallersOnly(EntryPoint = "uf_system_to_json", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int SystemToJson(IntPtr h, byte** json)
        {
            try { *json = OutStr(Get<SystemDescription>(h).ToJson().ToJson(true)); return Ok(); }
            catch (Exception ex) { return Fail(ex); }
        }

        [UnmanagedCallersOnly(EntryPoint = "uf_system_validate", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int SystemValidate(IntPtr h, byte** json)
        {
            try { *json = OutStr(Simulation.Validate(Get<SystemDescription>(h)).ToJson().ToJson(true)); return Ok(); }
            catch (Exception ex) { return Fail(ex); }
        }

        // ------------------------------------------------------------------ runs
        [UnmanagedCallersOnly(EntryPoint = "uf_run_create", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int RunCreate(IntPtr sys, byte* runJson, IntPtr* outH)
        {
            try
            {
                var s = Get<SystemDescription>(sys);
                var spec = RunSpec.Parse(Str(runJson) ?? throw new ArgumentException("run_json is null"), s.BaseDirectory ?? Directory.GetCurrentDirectory());
                *outH = NewHandle(new NativeRun { System = s, Spec = spec, Registry = ModelRegistry.CreateDefault() });
                return Ok();
            }
            catch (Exception ex) { return Fail(ex); }
        }

        [UnmanagedCallersOnly(EntryPoint = "uf_run_create_file", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int RunCreateFile(IntPtr sys, byte* path, IntPtr* outH)
        {
            try
            {
                var s = Get<SystemDescription>(sys);
                *outH = NewHandle(new NativeRun { System = s, Spec = RunSpec.Load(Str(path)), Registry = ModelRegistry.CreateDefault() });
                return Ok();
            }
            catch (Exception ex) { return Fail(ex); }
        }

        private static void Check(int rc, string what) { if (rc != 0) throw new CallbackException("callback '" + what + "' returned " + rc); }

        [UnmanagedCallersOnly(EntryPoint = "uf_run_set_time_response_callback", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int SetTimeResponse(IntPtr run, byte* name, IntPtr fn, IntPtr user, int carrierResolved)
        {
            try
            {
                var r = Get<NativeRun>(run); string n = Str(name);
                if (fn == IntPtr.Zero || string.IsNullOrEmpty(n)) throw new ArgumentException("name and fn are required");
                var f = (delegate* unmanaged[Cdecl]<IntPtr, UfResponseCtx*, double*, double*, int>)fn;
                r.Registry.RegisterTimeResponse(n, (ctx, re, im) =>
                {
                    var id = Encoding.UTF8.GetBytes((ctx.ElementId ?? "") + "\0");
                    var zeros = ctx.IntensityY == null ? new double[ctx.N] : null;
                    fixed (double* t = ctx.T, tl = ctx.TLab, I = ctx.Intensity, ix = ctx.IntensityX ?? ctx.Intensity, iy = ctx.IntensityY ?? zeros,
                           ii = ctx.InstantIntensity ?? ctx.Intensity, fld = ctx.Field, pre = re, pim = im)
                    fixed (byte* pid = id)
                    {
                        var c = new UfResponseCtx
                        {
                            N = ctx.N, T = t, TLab = tl, TArrival = ctx.TArrival, Z = ctx.Z, Length = ctx.ElementLength,
                            Intensity = I, IntensityX = ix, IntensityY = iy, InstantIntensity = ii, Field = fld,
                            Omega0 = ctx.Omega0, Area = ctx.EffectiveAreaM2, CarrierResolved = ctx.CarrierResolved ? 1 : 0, ElementId = pid,
                            X = ctx.X, Y = ctx.Y, Spatial = ctx.Spatial ? 1 : 0
                        };
                        Check(f(user, &c, pre, pim), n);
                    }
                }, carrierResolved != 0);
                return Ok();
            }
            catch (Exception ex) { return Fail(ex); }
        }

        /// <summary>uf_register_model_callback: one function for index, attenuation, n2, field, delayedResponse and callback signals (Models/ModelFunction.cs, Models/Signals.cs).
        /// The variable names are fixed per category (ModelCall.VariableNames) and kept alive by the closure; the call marshals pointers only.</summary>
        [UnmanagedCallersOnly(EntryPoint = "uf_register_model_callback", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int RegisterModelCallback(IntPtr run, byte* name, IntPtr fn, IntPtr user, int flags)
        {
            try
            {
                var r = Get<NativeRun>(run); string n = Str(name);
                if (fn == IntPtr.Zero || string.IsNullOrEmpty(n)) throw new ArgumentException("name and fn are required");
                if ((flags & ~7) != 0) throw new ArgumentException("unknown model callback flags " + flags + " (UF_MODEL_CARRIER_RESOLVED 1, UF_MODEL_COMPLEX 2, UF_MODEL_SP_PAIR 4)");
                var f = (delegate* unmanaged[Cdecl]<IntPtr, UfModelCtx*, double*, double*, int>)fn;
                r.Registry.RegisterFunction(n, call => InvokeModel(f, user, flags, n, call), (ModelFunctionFlags)flags);
                return Ok();
            }
            catch (Exception ex) { return Fail(ex); }
        }

        /// <summary>uf_register_population_callback: a population history callback (Physics/UserPopulation.cs), one call per evaluation.</summary>
        [UnmanagedCallersOnly(EntryPoint = "uf_register_population_callback", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int RegisterPopulationCallback(IntPtr run, byte* name, IntPtr fn, IntPtr user)
        {
            try
            {
                var r = Get<NativeRun>(run); string n = Str(name);
                if (fn == IntPtr.Zero || string.IsNullOrEmpty(n)) throw new ArgumentException("name and fn are required");
                var f = (delegate* unmanaged[Cdecl]<IntPtr, UfPopulationCtx*, int>)fn;
                r.Registry.RegisterPopulationFunction(n, call => InvokePopulation(f, user, n, call));
                return Ok();
            }
            catch (Exception ex) { return Fail(ex); }
        }

        private static void InvokePopulation(delegate* unmanaged[Cdecl]<IntPtr, UfPopulationCtx*, int> f, IntPtr user, string name, Physics.PopulationCall call)
        {
            var varNames = call.VariableOrder.Where(call.Vars.ContainsKey).ToArray();
            var names = varNames.Concat(call.Signals.Keys.Select(k => "signal:" + k)).ToArray();
            var arrays = varNames.Select(k => call.Vars[k]).Concat(call.Signals.Values).ToArray();
            int nv = names.Length, ns = call.StateNames.Length;
            var handles = new List<GCHandle>();
            IntPtr Pin(object o) { var h = GCHandle.Alloc(o, GCHandleType.Pinned); handles.Add(h); return h.AddrOfPinnedObject(); }
            try
            {
                var namePtrs = names.Select(x => Pin(Encoding.UTF8.GetBytes(x + "\0"))).ToArray();
                var valuePtrs = arrays.Select(a => Pin(a)).ToArray();
                var lengths = arrays.Select(a => a.Length).ToArray();
                var stateNamePtrs = call.StateNames.Select(x => Pin(Encoding.UTF8.GetBytes(x + "\0"))).ToArray();
                var statePtrs = call.States.Select(a => Pin(a)).ToArray();
                var id = Encoding.UTF8.GetBytes((call.ElementId ?? "") + "\0");
                var pj = Encoding.UTF8.GetBytes((call.ParamsJson ?? "{}") + "\0");
                fixed (IntPtr* pn = namePtrs, pv = valuePtrs, psn = stateNamePtrs, pst = statePtrs)
                fixed (int* pl = lengths)
                fixed (double* pi0 = call.InitialM3, pdn = call.Dn, pdk = call.Dk, pab = call.AbsorbedWPerM3, pem = call.EmittedWPerM3)
                fixed (byte* pid = id, ppj = pj)
                {
                    var c = new UfPopulationCtx
                    {
                        N = call.N, NVars = nv, Names = (byte**)pn, Values = (double**)pv, Lengths = pl, NStates = ns, StateNames = (byte**)psn, InitialM3 = pi0,
                        States = (double**)pst, Dn = pdn, Dk = pdk, Absorbed = pab, Emitted = pem, ElementId = pid, ParamsJson = ppj, Pass = call.Pass
                    };
                    Check(f(user, &c), name);
                }
            }
            finally
            {
                foreach (var h in handles) if (h.IsAllocated) h.Free();
            }
        }

        private static void InvokeModel(delegate* unmanaged[Cdecl]<IntPtr, UfModelCtx*, double*, double*, int> f, IntPtr user, int flags, string name, ModelCall call)
        {
            // the category's variables in their fixed order (ModelCall.VariableNames), then signals as "signal:<name>"
            var fixedNames = ModelCall.VariableNames(call.Category);
            var varNames = fixedNames.Where(call.Vars.ContainsKey).Concat(call.Vars.Keys.Where(k => Array.IndexOf(fixedNames, k) < 0)).ToArray();
            var names = varNames.Concat(call.Signals.Keys.Select(k => "signal:" + k)).ToArray();
            var arrays = varNames.Select(k => call.Vars[k]).Concat(call.Signals.Values).ToArray();
            int nv = names.Length;
            var nameBytes = new byte[nv][];
            var handles = new GCHandle[2 * nv];
            var namePtrs = new IntPtr[nv]; var valuePtrs = new IntPtr[nv]; var lengths = new int[nv];
            var id = Encoding.UTF8.GetBytes((call.ElementId ?? "") + "\0");
            var pj = Encoding.UTF8.GetBytes(call.ParamsJson + "\0");
            try
            {
                for (int i = 0; i < nv; i++)
                {
                    nameBytes[i] = Encoding.UTF8.GetBytes(names[i] + "\0");
                    handles[2 * i] = GCHandle.Alloc(nameBytes[i], GCHandleType.Pinned);
                    handles[2 * i + 1] = GCHandle.Alloc(arrays[i], GCHandleType.Pinned);
                    namePtrs[i] = handles[2 * i].AddrOfPinnedObject();
                    valuePtrs[i] = handles[2 * i + 1].AddrOfPinnedObject();
                    lengths[i] = arrays[i].Length;
                }
                // out_im only for an index registered as complex (UF_MODEL_COMPLEX); NULL otherwise
                var outIm = (flags & 2) != 0 ? call.OutIm : null;
                fixed (double* bre = call.BaseRe, bim = call.BaseIm, ore = call.OutRe, oim = outIm)
                fixed (IntPtr* pn = namePtrs, pv = valuePtrs)
                fixed (int* pl = lengths)
                fixed (byte* pid = id, ppj = pj)
                {
                    var c = new UfModelCtx
                    {
                        N = call.N, BaseRe = bre, BaseIm = bim, NVars = nv, Names = (byte**)pn, Values = (double**)pv, Lengths = pl,
                        Category = (int)call.Category, ElementId = pid, Layer = call.Layer, Pass = call.Pass, ParamsJson = ppj,
                        Mode = (int)call.Mode, Flags = flags
                    };
                    Check(f(user, &c, ore, oim), name);
                }
            }
            finally
            {
                foreach (var h in handles) if (h.IsAllocated) h.Free();
            }
        }

        [UnmanagedCallersOnly(EntryPoint = "uf_run_set_index_callback", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int SetIndex(IntPtr run, byte* name, IntPtr fn, IntPtr user)
        {
            try
            {
                var r = Get<NativeRun>(run); string n = Str(name);
                var f = (delegate* unmanaged[Cdecl]<IntPtr, int, double*, double*, int>)fn;
                r.Registry.RegisterCallback(n, (IndexCallback)((w, o) => { fixed (double* pw = w, po = o) Check(f(user, w.Length, pw, po), n); }));
                return Ok();
            }
            catch (Exception ex) { return Fail(ex); }
        }

        [UnmanagedCallersOnly(EntryPoint = "uf_run_set_filter_callback", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int SetFilter(IntPtr run, byte* name, IntPtr fn, IntPtr user)
        {
            try
            {
                var r = Get<NativeRun>(run); string n = Str(name);
                var f = (delegate* unmanaged[Cdecl]<IntPtr, int, double*, double*, double*, int>)fn;
                r.Registry.RegisterCallback(n, (FilterCallback)((w, t, p) => { fixed (double* pw = w, pt = t, pp = p) Check(f(user, w.Length, pw, pt, pp), n); }));
                return Ok();
            }
            catch (Exception ex) { return Fail(ex); }
        }

        [UnmanagedCallersOnly(EntryPoint = "uf_run_set_beam_callback", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int SetBeam(IntPtr run, byte* name, IntPtr fn, IntPtr user)
        {
            try
            {
                var r = Get<NativeRun>(run); string n = Str(name);
                var f = (delegate* unmanaged[Cdecl]<IntPtr, int, double*, double*, double*, int>)fn;
                r.Registry.RegisterCallback(n, (BeamCallback)((z, x, y) => { fixed (double* pz = z, px = x, py = y) Check(f(user, z.Length, pz, px, py), n); }));
                return Ok();
            }
            catch (Exception ex) { return Fail(ex); }
        }

        [UnmanagedCallersOnly(EntryPoint = "uf_run_set_field_callback", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int SetField(IntPtr run, byte* name, IntPtr fn, IntPtr user)
        {
            try
            {
                var r = Get<NativeRun>(run); string n = Str(name);
                var f = (delegate* unmanaged[Cdecl]<IntPtr, int, double*, double*, double*, double*, int>)fn;
                r.Registry.RegisterCallback(n, (FieldCallback)((x, y, z, o) => { fixed (double* px = x, py = y, pz = z, po = o) Check(f(user, x.Length, px, py, pz, po), n); }));
                return Ok();
            }
            catch (Exception ex) { return Fail(ex); }
        }

        [UnmanagedCallersOnly(EntryPoint = "uf_run_set_array_callback", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int SetArray(IntPtr run, byte* name, IntPtr fn, IntPtr user)
        {
            try
            {
                var r = Get<NativeRun>(run); string n = Str(name);
                var f = (delegate* unmanaged[Cdecl]<IntPtr, int, double*, double*, int>)fn;
                // usable both where an ArrayCallback and where an IndexCallback (alpha(omega)) is expected
                r.Registry.RegisterCallback(n, (ArrayCallback)((x, y) => { fixed (double* px = x, py = y) Check(f(user, x.Length, px, py), n); }));
                r.Registry.RegisterCallback(n + "#index", (IndexCallback)((x, y) => { fixed (double* px = x, py = y) Check(f(user, x.Length, px, py), n); }));
                return Ok();
            }
            catch (Exception ex) { return Fail(ex); }
        }

        [UnmanagedCallersOnly(EntryPoint = "uf_run_set_element_callback", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int SetElement(IntPtr run, byte* name, IntPtr fn, IntPtr user)
        {
            try
            {
                var r = Get<NativeRun>(run); string n = Str(name);
                if (fn == IntPtr.Zero || string.IsNullOrEmpty(n)) throw new ArgumentException("name and fn are required");
                var f = (delegate* unmanaged[Cdecl]<IntPtr, UfElementCtx*, int>)fn;
                r.Registry.RegisterCallback(n, (ElementCallback)(ctx =>
                {
                    var id = Encoding.UTF8.GetBytes((ctx.ElementId ?? "") + "\0");
                    var pj = Encoding.UTF8.GetBytes((ctx.ParamsJson ?? "{}") + "\0");
                    fixed (double* w = ctx.Omega, t = ctx.T, xr = ctx.AxRe, xi = ctx.AxIm, yr = ctx.AyRe, yi = ctx.AyIm)
                    fixed (byte* pid = id, ppj = pj)
                    {
                        var c = new UfElementCtx { N = ctx.N, Omega = w, T = t, Omega0 = ctx.Omega0, Dt = ctx.DtS, AxRe = xr, AxIm = xi, AyRe = yr, AyIm = yi, Arrival = ctx.ArrivalS, ElementId = pid, ParamsJson = ppj, IsProbe = ctx.IsProbe ? 1 : 0 };
                        Check(f(user, &c), n);
                    }
                }));
                return Ok();
            }
            catch (Exception ex) { return Fail(ex); }
        }

        [UnmanagedCallersOnly(EntryPoint = "uf_run_set_progress_callback", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int SetProgress(IntPtr run, IntPtr fn, IntPtr user)
        {
            try
            {
                var r = Get<NativeRun>(run);
                r.Progress = (delegate* unmanaged[Cdecl]<IntPtr, byte*, int, int, double, int>)fn;
                r.ProgressUser = user;
                return Ok();
            }
            catch (Exception ex) { return Fail(ex); }
        }

        [UnmanagedCallersOnly(EntryPoint = "uf_run_execute", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int RunExecute(IntPtr run, IntPtr* outRes)
        {
            try
            {
                var r = Get<NativeRun>(run);
                if (outRes == null) throw new ArgumentException("out is null");
                var cts = new CancellationTokenSource();
                ProgressCallback prog = null;
                if (r.Progress != null)
                {
                    var pf = r.Progress; var pu = r.ProgressUser;
                    prog = (id, i, n, f) =>
                    {
                        var b = Encoding.UTF8.GetBytes((id ?? "") + "\0");
                        fixed (byte* pb = b) if (pf(pu, pb, i, n, f) != 0) cts.Cancel();
                    };
                }
                var res = Simulation.Run(r.System, r.Spec, r.Registry, prog, cts.Token);
                *outRes = NewHandle(res);
                return Ok();
            }
            catch (Exception ex) { return Fail(ex); }
        }

        // ------------------------------------------------------------------ results
        [UnmanagedCallersOnly(EntryPoint = "uf_result_summary_json", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int ResultSummary(IntPtr h, byte** json)
        {
            try { *json = OutStr(Get<RunResult>(h).SummaryJson().ToJson(true)); return Ok(); }
            catch (Exception ex) { return Fail(ex); }
        }

        [UnmanagedCallersOnly(EntryPoint = "uf_result_provenance_json", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int ResultProvenance(IntPtr h, byte** json)
        {
            try { *json = OutStr(Get<RunResult>(h).Compiled.Provenance.ToJson().ToJson(true)); return Ok(); }
            catch (Exception ex) { return Fail(ex); }
        }

        [UnmanagedCallersOnly(EntryPoint = "uf_result_array_names", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int ResultArrayNames(IntPtr h, byte** json)
        {
            try { *json = OutStr(JsonValue.FromArray(Get<RunResult>(h).Arrays().Select(a => a.Name)).ToJson(false)); return Ok(); }
            catch (Exception ex) { return Fail(ex); }
        }

        [UnmanagedCallersOnly(EntryPoint = "uf_result_array_info", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int ResultArrayInfo(IntPtr h, byte* name, int* ndim, long* shape4, long* length)
        {
            try
            {
                var a = Get<RunResult>(h).GetArray(Str(name)) ?? throw new KeyNotFoundException("no array named '" + Str(name) + "'");
                if (ndim != null) *ndim = a.Shape.Length;
                if (shape4 != null) for (int i = 0; i < Math.Min(4, a.Shape.Length); i++) shape4[i] = a.Shape[i];
                if (length != null) *length = a.Data.Length;
                return Ok();
            }
            catch (Exception ex) { return Fail(ex); }
        }

        [UnmanagedCallersOnly(EntryPoint = "uf_result_array_copy", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int ResultArrayCopy(IntPtr h, byte* name, double* dest, long capacity)
        {
            try
            {
                var a = Get<RunResult>(h).GetArray(Str(name)) ?? throw new KeyNotFoundException("no array named '" + Str(name) + "'");
                if (dest == null) throw new ArgumentException("dest is null");
                if (capacity < a.Data.Length) { SetError("buffer holds " + capacity + " values, array has " + a.Data.Length); return E_BUFFER; }
                Marshal.Copy(a.Data, 0, (IntPtr)dest, a.Data.Length);
                return Ok();
            }
            catch (Exception ex) { return Fail(ex); }
        }

        [UnmanagedCallersOnly(EntryPoint = "uf_result_write", CallConvs = new[] { typeof(CallConvCdecl) })]
        public static int ResultWrite(IntPtr h, byte* dir)
        {
            try { Get<RunResult>(h).WriteAll(Str(dir) ?? throw new ArgumentException("directory is null")); return Ok(); }
            catch (Exception ex) { return Fail(ex); }
        }
    }
}
