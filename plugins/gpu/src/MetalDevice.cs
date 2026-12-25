// MetalDevice.cs -- the "metal" compute back-end: Apple GPUs through Metal, in single precision (FP32) only.
//
// No NuGet package and no Objective-C binding library: the Objective-C runtime (libobjc) and Metal.framework are loaded
// at run time (NativeLib) and every Objective-C message is sent through objc_msgSend cast to a typed unmanaged function
// pointer, one cast per prototype (never as a variadic call: arm64 passes variadic arguments differently). No selector
// returns a struct (x86_64 would need objc_msgSend_stret). Objects returned autoreleased (command buffers, encoders,
// strings) are retained inside an autorelease pool that is popped at once, and released explicitly, so worker threads
// leak nothing. On any OS but macOS the back-end reports why it is unavailable without touching libobjc.
//
// The kernels are the single-precision program of Kernels.cs translated to Metal Shading Language (MetalSource.cs), so
// the Metal back-end runs exactly what the OpenCL back-end runs with compute.precision "single": the 1-D envelope
// stepper (Kerr, Raman, self-steepening, dispersion, loss) and the chi(2) coupled-wave stepper, with the built-in FFT.
// Its devices have no double precision: they are listed (`ultrafast devices`) but used only for compute.precision
// "single" (GpuBackend.SingleOnly), never for a double or mixed run.
//
//   sealed class MetalApi                                   libobjc + Metal entry points
//     static MetalApi TryLoad(out string why)
//     IntPtr Send(IntPtr obj, string selector) ...          typed objc_msgSend helpers
//   sealed class MetalDeviceRef { IntPtr Device; ComputeDeviceInfo Info; }
//   sealed class MetalContext : GpuContext                  command queue, compiled library, one pipeline per kernel
//     MetalContext(MetalApi api, MetalDeviceRef dev)        compiles MetalSource.Generate() (math mode safe, precise functions)
//   sealed class MetalStream : GpuStream                    one open command buffer, serial compute encoder; Read / Write
//                                                           commit and wait, then copy through the shared buffer memory
//   sealed class MetalBackend : GpuBackend                  "metal", priority 5 (below "opencl"); ULTRAFAST_METAL=0 disables it
//
// Docs: docs/plugins/gpu.md (Metal); design: docs/design/architecture.md; tests: MetalTests.

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using UltrafastEngine.Numerics;

namespace UltrafastEngine.Plugins.Gpu
{
    /// <summary>MTLSize: three NSUInteger (passed by value to dispatchThreadgroups:threadsPerThreadgroup:).</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct MtlSize
    {
        public nuint Width, Height, Depth;
        public MtlSize(long w) { Width = (nuint)w; Height = 1; Depth = 1; }
    }

    /// <summary>The Objective-C runtime and the Metal C entry points, loaded at run time (macOS only).</summary>
    public sealed unsafe class MetalApi
    {
        public const string ObjcPath = "/usr/lib/libobjc.A.dylib";
        public const string MetalPath = "/System/Library/Frameworks/Metal.framework/Metal";
        public const string FoundationPath = "/System/Library/Frameworks/Foundation.framework/Foundation";

        public readonly NativeLib Objc, Metal, Foundation;
        private readonly delegate* unmanaged[Cdecl]<byte*, IntPtr> _getClass, _selRegister;
        private readonly delegate* unmanaged[Cdecl]<IntPtr> _poolPush;
        private readonly delegate* unmanaged[Cdecl]<IntPtr, void> _poolPop;
        private readonly delegate* unmanaged[Cdecl]<IntPtr, IntPtr> _retain;
        private readonly delegate* unmanaged[Cdecl]<IntPtr, void> _release;
        private readonly IntPtr _msgSend;
        /// <summary>MTLCopyAllDevices (macOS): an NSArray of every Metal device, retained.</summary>
        public readonly delegate* unmanaged[Cdecl]<IntPtr> CopyAllDevices;
        public readonly delegate* unmanaged[Cdecl]<IntPtr> CreateSystemDefaultDevice;

        private readonly Dictionary<string, IntPtr> _sels = new Dictionary<string, IntPtr>(StringComparer.Ordinal);

        private MetalApi(NativeLib objc, NativeLib metal, NativeLib foundation)
        {
            Objc = objc; Metal = metal; Foundation = foundation;
            _getClass = (delegate* unmanaged[Cdecl]<byte*, IntPtr>)objc.Get("objc_getClass");
            _selRegister = (delegate* unmanaged[Cdecl]<byte*, IntPtr>)objc.Get("sel_registerName");
            _poolPush = (delegate* unmanaged[Cdecl]<IntPtr>)objc.Get("objc_autoreleasePoolPush");
            _poolPop = (delegate* unmanaged[Cdecl]<IntPtr, void>)objc.Get("objc_autoreleasePoolPop");
            _retain = (delegate* unmanaged[Cdecl]<IntPtr, IntPtr>)objc.Get("objc_retain");
            _release = (delegate* unmanaged[Cdecl]<IntPtr, void>)objc.Get("objc_release");
            _msgSend = objc.Get("objc_msgSend");
            CreateSystemDefaultDevice = (delegate* unmanaged[Cdecl]<IntPtr>)metal.Get("MTLCreateSystemDefaultDevice");
            var all = metal.Find("MTLCopyAllDevices");
            CopyAllDevices = (delegate* unmanaged[Cdecl]<IntPtr>)all;
        }

        /// <summary>Loads libobjc, Foundation and Metal (macOS, 64-bit), or null with the reason.</summary>
        public static MetalApi TryLoad(out string why)
        {
            why = null;
            if (!NativeLib.IsMac) { why = "Metal is available on macOS only"; return null; }
            if (IntPtr.Size != 8) { why = "the GPU back-ends need a 64-bit process"; return null; }
            var objc = NativeLib.TryLoad(new[] { ObjcPath, "libobjc.dylib" }, out var t1);
            if (objc == null) { why = "the Objective-C runtime was not found (tried " + t1 + ")"; return null; }
            var foundation = NativeLib.TryLoad(new[] { FoundationPath }, out var t2);
            if (foundation == null) { why = "Foundation.framework was not found (tried " + t2 + ")"; return null; }
            var metal = NativeLib.TryLoad(new[] { MetalPath }, out var t3);
            if (metal == null) { why = "Metal.framework was not found (tried " + t3 + ")"; return null; }
            try { return new MetalApi(objc, metal, foundation); }
            catch (Exception ex) { why = "Metal: " + ex.Message; return null; }
        }

        public IntPtr Class(string name)
        {
            var b = Encoding.ASCII.GetBytes(name + "\0");
            fixed (byte* p = b) return _getClass(p);
        }

        public IntPtr Sel(string name)
        {
            lock (_sels)
            {
                if (_sels.TryGetValue(name, out var s)) return s;
                var b = Encoding.ASCII.GetBytes(name + "\0");
                fixed (byte* p = b) s = _selRegister(p);
                _sels[name] = s;
                return s;
            }
        }

        public IntPtr PoolPush() => _poolPush();
        public void PoolPop(IntPtr p) => _poolPop(p);
        public IntPtr Retain(IntPtr o) => o == IntPtr.Zero ? o : _retain(o);
        public void Release(IntPtr o) { if (o != IntPtr.Zero) _release(o); }

        // typed objc_msgSend, one prototype each
        public IntPtr Send(IntPtr o, string sel) => ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr>)_msgSend)(o, Sel(sel));
        public IntPtr Send(IntPtr o, string sel, IntPtr a) => ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, IntPtr>)_msgSend)(o, Sel(sel), a);
        public IntPtr SendIndex(IntPtr o, string sel, nuint a) => ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr, nuint, IntPtr>)_msgSend)(o, Sel(sel), a);
        public ulong SendU64(IntPtr o, string sel) => ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr, ulong>)_msgSend)(o, Sel(sel));
        public long SendI64(IntPtr o, string sel) => ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr, long>)_msgSend)(o, Sel(sel));
        public bool SendBool(IntPtr o, string sel) => ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr, byte>)_msgSend)(o, Sel(sel)) != 0;
        public void SendVoid(IntPtr o, string sel) => ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr, void>)_msgSend)(o, Sel(sel));
        public void SendVoid(IntPtr o, string sel, IntPtr a) => ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, void>)_msgSend)(o, Sel(sel), a);
        public void SendVoidI64(IntPtr o, string sel, long a) => ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr, long, void>)_msgSend)(o, Sel(sel), a);
        public void SendVoidBool(IntPtr o, string sel, bool a) => ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr, byte, void>)_msgSend)(o, Sel(sel), (byte)(a ? 1 : 0));
        public bool Responds(IntPtr o, string sel) => ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, byte>)_msgSend)(o, Sel("respondsToSelector:"), Sel(sel)) != 0;

        public IntPtr NewLibrary(IntPtr device, IntPtr source, IntPtr options, out IntPtr error)
        {
            IntPtr e = IntPtr.Zero;
            var r = ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, IntPtr, IntPtr*, IntPtr>)_msgSend)(device, Sel("newLibraryWithSource:options:error:"), source, options, &e);
            error = e; return r;
        }

        public IntPtr NewPipeline(IntPtr device, IntPtr function, out IntPtr error)
        {
            IntPtr e = IntPtr.Zero;
            var r = ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, IntPtr*, IntPtr>)_msgSend)(device, Sel("newComputePipelineStateWithFunction:error:"), function, &e);
            error = e; return r;
        }

        public IntPtr NewBuffer(IntPtr device, nuint length, nuint options) => ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr, nuint, nuint, IntPtr>)_msgSend)(device, Sel("newBufferWithLength:options:"), length, options);
        public void SetBuffer(IntPtr enc, IntPtr buf, nuint offset, nuint index) => ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, nuint, nuint, void>)_msgSend)(enc, Sel("setBuffer:offset:atIndex:"), buf, offset, index);
        public void SetBytes(IntPtr enc, void* bytes, nuint length, nuint index) => ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr, void*, nuint, nuint, void>)_msgSend)(enc, Sel("setBytes:length:atIndex:"), bytes, length, index);
        public void Dispatch(IntPtr enc, MtlSize groups, MtlSize perGroup) => ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr, MtlSize, MtlSize, void>)_msgSend)(enc, Sel("dispatchThreadgroups:threadsPerThreadgroup:"), groups, perGroup);
        public void BlitCopy(IntPtr enc, IntPtr src, nuint so, IntPtr dst, nuint dOff, nuint size) =>
            ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr, IntPtr, nuint, IntPtr, nuint, nuint, void>)_msgSend)(enc, Sel("copyFromBuffer:sourceOffset:toBuffer:destinationOffset:size:"), src, so, dst, dOff, size);

        /// <summary>An autoreleased NSString of <paramref name="s"/> (call inside an autorelease pool).</summary>
        public IntPtr NsString(string s)
        {
            var b = Encoding.UTF8.GetBytes(s + "\0");
            fixed (byte* p = b) return ((delegate* unmanaged[Cdecl]<IntPtr, IntPtr, byte*, IntPtr>)_msgSend)(Class("NSString"), Sel("stringWithUTF8String:"), p);
        }

        /// <summary>The text of an NSString (empty for nil).</summary>
        public string Str(IntPtr nsString)
        {
            if (nsString == IntPtr.Zero) return "";
            var p = Send(nsString, "UTF8String");
            return p == IntPtr.Zero ? "" : Utf8(p);
        }

        /// <summary>The localized description of an NSError (empty for nil).</summary>
        public string ErrorText(IntPtr nsError) => nsError == IntPtr.Zero ? "" : Str(Send(nsError, "localizedDescription"));

        private static string Utf8(IntPtr p)
        {
            byte* b = (byte*)p; int n = 0; while (b[n] != 0) n++;
            return Encoding.UTF8.GetString(b, n);
        }
    }

    /// <summary>A Metal device as the back-end lists it.</summary>
    public sealed class MetalDeviceRef
    {
        public IntPtr Device;
        public ComputeDeviceInfo Info;
    }

    /// <summary>The Metal back-end's context: one device, one command queue, the compiled single-precision program.</summary>
    public sealed unsafe class MetalContext : GpuContext
    {
        internal readonly MetalApi Api;
        internal readonly IntPtr Device, Queue;
        private IntPtr _library;
        private readonly Dictionary<string, IntPtr> _pipelines = new Dictionary<string, IntPtr>(StringComparer.Ordinal);
        /// <summary>The generated MSL program (for diagnostics).</summary>
        public string MslSource { get; private set; }
        /// <summary>The largest threadgroup every pipeline accepts (maxTotalThreadsPerThreadgroup), before the cap of 256.</summary>
        public int PipelineMaxThreads { get; private set; } = int.MaxValue;
        /// <summary>Which compile options were used ("mathMode safe, precise functions" or "fastMathEnabled NO").</summary>
        public string MathOptions { get; private set; }

        public MetalContext(MetalApi api, MetalDeviceRef dev)
        {
            Api = api; Device = dev.Device; Info = dev.Info;
            Queue = api.Send(Device, "newCommandQueue");
            if (Queue == IntPtr.Zero) throw new GpuException("Metal: newCommandQueue returned nil on " + Info.Name);
            MaxGroups = 1024;
            EnsureSingle();
        }

        /// <summary>Compiles the MSL form of the single-precision program (the OpenCL <paramref name="source"/> handed in by the base class is
        /// not used: <see cref="MetalSource.Generate()"/> translates <see cref="Kernels.Header"/> + <see cref="Kernels.Body"/>) and makes one pipeline per kernel.</summary>
        protected override void BuildSingle(string source)
        {
            string msl = MetalSource.Generate();
            MslSource = msl;
            _library = Compile(msl, out int maxThreads, text => MslSource = text);
            PipelineMaxThreads = maxThreads;
            int gs = 256; while (gs > 1 && gs > maxThreads) gs >>= 1;   // the reductions use LOC arrays of 256 and need a power of two
            GroupSize = gs;
        }

        /// <summary>Compile an MSL program and add one pipeline per kernel; returns its library (released with the context).</summary>
        private IntPtr Compile(string msl, out int maxThreads, Action<string> changed)
        {
            var pool = Api.PoolPush();
            try
            {
                var opts = Api.Send(Api.Class("MTLCompileOptions"), "new");
                if (Api.Responds(opts, "setMathMode:"))
                {
                    Api.SendVoidI64(opts, "setMathMode:", 0);                       // MTLMathModeSafe: no reassociation (fused a * b + c is still allowed: the pragma in MetalSource.Platform forbids it)
                    Api.SendVoidI64(opts, "setMathFloatingPointFunctions:", 1);     // MTLMathFloatingPointFunctionsPrecise
                    MathOptions = "mathMode safe, precise functions";
                }
                else { Api.SendVoidBool(opts, "setFastMathEnabled:", false); MathOptions = "fastMathEnabled NO"; }
                var lib = Api.NewLibrary(Device, Api.NsString(msl), opts, out var err);
                if (lib == IntPtr.Zero && msl.Contains(MetalSource.ContractOff) && Api.ErrorText(err).IndexOf("pragma", StringComparison.OrdinalIgnoreCase) >= 0)
                {   // an older Metal compiler without the fp contract pragma: compile without it and say so in MathOptions
                    var first = Api.ErrorText(err);
                    msl = msl.Replace(MetalSource.ContractOff, ""); changed?.Invoke(msl);
                    lib = Api.NewLibrary(Device, Api.NsString(msl), opts, out err);
                    if (lib != IntPtr.Zero) MathOptions += "; fp contract pragma refused (" + first.Split('\n')[0] + ")";
                }
                else if (lib != IntPtr.Zero) MathOptions += ", fp contract off";
                Api.Release(opts);
                if (lib == IntPtr.Zero) throw new GpuException("Metal kernel build failed on " + Info.Name + ":\n" + Api.ErrorText(err));
                var names = Api.Send(lib, "functionNames");
                long count = (long)Api.SendU64(names, "count");
                maxThreads = int.MaxValue;
                for (long i = 0; i < count; i++)
                {
                    var ns = Api.SendIndex(names, "objectAtIndex:", (nuint)i);
                    string name = Api.Str(ns);
                    var fn = Api.Send(lib, "newFunctionWithName:", ns);
                    if (fn == IntPtr.Zero) throw new GpuException("Metal: newFunctionWithName " + name + " returned nil");
                    var pso = Api.NewPipeline(Device, fn, out var perr);
                    Api.Release(fn);
                    if (pso == IntPtr.Zero) throw new GpuException("Metal: pipeline of " + name + " failed: " + Api.ErrorText(perr));
                    maxThreads = (int)Math.Min(maxThreads, (long)Api.SendU64(pso, "maxTotalThreadsPerThreadgroup"));
                    lock (_pipelines) _pipelines[name] = pso;
                }
                return lib;
            }
            finally { Api.PoolPop(pool); }
        }

        private readonly Dictionary<string, IntPtr> _extraLibraries = new Dictionary<string, IntPtr>(StringComparer.Ordinal);

        /// <summary>A generated kernel (a user-response kernel in its single-precision form): the OpenCL-style <paramref name="source"/>
        /// (<see cref="Kernels.Header"/> + body) translated to MSL like the built-in program.</summary>
        protected override void BuildProgram(string kernelName, string source, bool single)
        {
            if (!single) throw new GpuException("Metal runs single precision only; the generated kernel " + kernelName + " is double precision");
            if (!source.StartsWith(Kernels.Header, StringComparison.Ordinal)) throw new GpuException("Metal: the generated kernel " + kernelName + " does not start with the kernel header");
            var lib = Compile(MetalSource.Generate(Kernels.Header, source.Substring(Kernels.Header.Length)), out int maxThreads, null);
            lock (_extraLibraries) _extraLibraries[kernelName] = lib;
            if (maxThreads < GroupSize) throw new GpuException("Metal: the generated kernel " + kernelName + " allows only " + maxThreads + " threads per group");
        }

        internal IntPtr Pipeline(string name)
        {
            lock (_pipelines)
                if (_pipelines.TryGetValue(name, out var p)) return p;
            throw new GpuException("Metal: kernel " + name + " is not in the Metal program (the Metal back-end runs the single-precision kernels only)");
        }

        protected override void DropProgram(string kernelName)
        {
            lock (_pipelines) { if (_pipelines.TryGetValue(kernelName, out var p)) { _pipelines.Remove(kernelName); Api.Release(p); } }
            lock (_extraLibraries) { if (_extraLibraries.TryGetValue(kernelName, out var l)) { _extraLibraries.Remove(kernelName); Api.Release(l); } }
        }

        public override GpuBuffer Alloc(long bytes)
        {
            Reserve(bytes);
            var b = Api.NewBuffer(Device, (nuint)Math.Max(16, bytes), 0 /* MTLResourceStorageModeShared */);
            if (b == IntPtr.Zero) { Track(-bytes); throw new GpuException("Metal: newBufferWithLength (" + bytes + " bytes) returned nil"); }
            return new MetalBuffer(this, b, Api.Send(b, "contents"), bytes);
        }

        public override GpuStream CreateStream() => new MetalStream(this);

        private int _disposed;
        public override void Dispose()
        {
            if (System.Threading.Interlocked.Exchange(ref _disposed, 1) != 0) return;
            lock (_pipelines) { foreach (var p in _pipelines.Values) Api.Release(p); _pipelines.Clear(); }
            lock (_extraLibraries) { foreach (var l in _extraLibraries.Values) Api.Release(l); _extraLibraries.Clear(); }
            Api.Release(_library); _library = IntPtr.Zero;
            Api.Release(Queue);
        }

        internal sealed class MetalBuffer : GpuBuffer
        {
            private readonly MetalContext _c;
            public IntPtr Handle;
            public readonly IntPtr Contents;
            public MetalBuffer(MetalContext c, IntPtr h, IntPtr contents, long bytes) { _c = c; Handle = h; Contents = contents; Bytes = bytes; }
            public override void Dispose() { if (Handle != IntPtr.Zero) { _c.Api.Release(Handle); Handle = IntPtr.Zero; _c.Track(-Bytes); } }
        }
    }

    /// <summary>An in-order Metal stream: launches are encoded into one open command buffer (a serial compute encoder, so each dispatch
    /// sees the writes of the one before); Read, Write and Finish commit it, wait, and check its status.</summary>
    public sealed unsafe class MetalStream : GpuStream
    {
        private readonly MetalContext _c;
        private readonly MetalApi _api;
        private IntPtr _cb, _enc;
        private bool _blit;

        public MetalStream(MetalContext c) { _c = c; _api = c.Api; Context = c; }

        private void EnsureCommandBuffer()
        {
            if (_cb != IntPtr.Zero) return;
            var pool = _api.PoolPush();
            try
            {
                _cb = _api.Retain(_api.Send(_c.Queue, "commandBuffer"));
                if (_cb == IntPtr.Zero) throw new GpuException("Metal: commandBuffer returned nil");
            }
            finally { _api.PoolPop(pool); }
        }

        private void EndEncoder()
        {
            if (_enc == IntPtr.Zero) return;
            _api.SendVoid(_enc, "endEncoding");
            _api.Release(_enc);
            _enc = IntPtr.Zero;
        }

        private void Encoder(bool blit)
        {
            if (_enc != IntPtr.Zero && _blit == blit) return;
            EndEncoder();
            EnsureCommandBuffer();
            var pool = _api.PoolPush();
            try
            {
                _enc = _api.Retain(_api.Send(_cb, blit ? "blitCommandEncoder" : "computeCommandEncoder"));
                if (_enc == IntPtr.Zero) throw new GpuException("Metal: " + (blit ? "blit" : "compute") + "CommandEncoder returned nil");
                _blit = blit;
            }
            finally { _api.PoolPop(pool); }
        }

        /// <summary>Commits the open command buffer and waits for it; throws <see cref="GpuException"/> when the device reports an error.</summary>
        private void Flush()
        {
            EndEncoder();
            if (_cb == IntPtr.Zero) return;
            var cb = _cb; _cb = IntPtr.Zero;
            var pool = _api.PoolPush();
            try
            {
                _api.SendVoid(cb, "commit");
                _api.SendVoid(cb, "waitUntilCompleted");
                long status = _api.SendI64(cb, "status");   // MTLCommandBufferStatusCompleted 4, Error 5
                if (status != 4) throw new GpuException("Metal command buffer failed on " + _c.Info.Name + " (status " + status + "): " + _api.ErrorText(_api.Send(cb, "error")), (int)status);
            }
            finally { _api.PoolPop(pool); _api.Release(cb); }
        }

        public override void Launch(string kernel, int groups, params KArg[] args)
        {
            var pso = _c.Pipeline(kernel);
            Encoder(false);
            _api.SendVoid(_enc, "setComputePipelineState:", pso);
            byte* packed = stackalloc byte[4 * 64];
            int nb = 0, bytes = 0;
            for (int i = 0; i < args.Length; i++)
            {
                var a = args[i];
                switch (a.Kind)
                {
                    case 0: _api.SetBuffer(_enc, ((MetalContext.MetalBuffer)a.Buffer).Handle, 0, (nuint)nb++); break;
                    case 1: if (bytes >= 4 * 64) throw new GpuException("Metal: too many scalar arguments for " + kernel); *(int*)(packed + bytes) = a.I; bytes += 4; break;
                    case 3: if (bytes >= 4 * 64) throw new GpuException("Metal: too many scalar arguments for " + kernel); *(float*)(packed + bytes) = (float)a.D; bytes += 4; break;
                    default: throw new GpuException("Metal: kernel " + kernel + " was given a double argument (#" + i + "); the Metal back-end runs single precision only");
                }
            }
            if (bytes > 0) _api.SetBytes(_enc, packed, (nuint)bytes, (nuint)nb);
            _api.Dispatch(_enc, new MtlSize(Math.Max(1, groups)), new MtlSize(_c.GroupSize));
        }

        public override void Write(GpuBuffer dst, long off, void* src, long bytes)
        {
            if (bytes <= 0) return;
            var b = (MetalContext.MetalBuffer)dst;
            if (off < 0 || off + bytes > Math.Max(16, b.Bytes)) throw new GpuException("Metal: write outside the buffer");
            Flush();   // earlier launches must see the old contents
            Buffer.MemoryCopy(src, (byte*)b.Contents + off, bytes, bytes);
        }

        public override void Read(GpuBuffer src, long off, void* dst, long bytes)
        {
            if (bytes <= 0) return;
            var b = (MetalContext.MetalBuffer)src;
            if (off < 0 || off + bytes > Math.Max(16, b.Bytes)) throw new GpuException("Metal: read outside the buffer");
            Flush();
            Buffer.MemoryCopy((byte*)b.Contents + off, dst, bytes, bytes);
        }

        public override void Copy(GpuBuffer src, long so, GpuBuffer dst, long dOff, long bytes)
        {
            if (bytes <= 0) return;
            Encoder(true);
            _api.BlitCopy(_enc, ((MetalContext.MetalBuffer)src).Handle, (nuint)so, ((MetalContext.MetalBuffer)dst).Handle, (nuint)dOff, (nuint)bytes);
        }

        public override void Finish() => Flush();

        public override void Dispose()
        {
            try { Flush(); } catch (GpuException) { }
        }
    }

    /// <summary>"metal": Apple GPUs through Metal, single precision only (compute.precision "single"); macOS only.</summary>
    public sealed class MetalBackend : GpuBackend
    {
        private MetalApi _api;
        private readonly List<MetalDeviceRef> _refs = new List<MetalDeviceRef>();
        public override string Name => "metal";
        /// <summary>Below "opencl" (10): under "auto" the OpenCL Apple GPU is taken first while Apple ships OpenCL; Metal takes over when it does not.</summary>
        public override int Priority => 5;

        protected override unsafe string Discover(List<ComputeDeviceInfo> devices, List<string> notes)
        {
            if (Environment.GetEnvironmentVariable("ULTRAFAST_METAL") == "0") return "Metal is disabled by ULTRAFAST_METAL=0";
            _api = MetalApi.TryLoad(out var why);
            if (_api == null) return why;
            var list = new List<IntPtr>();
            var pool = _api.PoolPush();
            try
            {
                if (_api.CopyAllDevices != null)
                {
                    var arr = _api.CopyAllDevices();   // retained array: kept for the process (it retains the devices)
                    long n = arr == IntPtr.Zero ? 0 : (long)_api.SendU64(arr, "count");
                    for (long i = 0; i < n; i++) list.Add(_api.SendIndex(arr, "objectAtIndex:", (nuint)i));
                }
                if (list.Count == 0) { var d = _api.CreateSystemDefaultDevice(); if (d != IntPtr.Zero) list.Add(d); }
                if (list.Count == 0) return "no Metal device (MTLCopyAllDevices and MTLCreateSystemDefaultDevice returned none)";
                foreach (var d in list)
                {
                    string name = _api.Str(_api.Send(d, "name"));
                    bool unified = _api.SendBool(d, "hasUnifiedMemory");
                    long mem = (long)_api.SendU64(d, "recommendedMaxWorkingSetSize");
                    var info = new ComputeDeviceInfo
                    {
                        Backend = "metal", Index = devices.Count, Name = name, Vendor = name.StartsWith("Apple", StringComparison.Ordinal) ? "Apple" : "",
                        Driver = "Metal (" + MetalApi.MetalPath + ")", ComputeUnits = 0, MemoryBytes = mem, DoublePrecision = false, Usable = false,
                        Notes = "GPU" + (unified ? ", unified memory" : "") + "; single precision only (Metal has no FP64): used only with compute.precision \"single\""
                    };
                    devices.Add(info);
                    _refs.Add(new MetalDeviceRef { Device = d, Info = info });
                }
            }
            finally { _api.PoolPop(pool); }
            notes.Add("Metal");
            return null;
        }

        protected override bool SingleOnly(int index) => index >= 0 && index < _refs.Count;
        protected override GpuContext CreateContext(int index) => new MetalContext(_api, _refs[index]);
    }
}
