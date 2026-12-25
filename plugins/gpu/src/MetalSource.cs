// MetalSource.cs -- the Metal Shading Language (MSL) program of the "metal" back-end, generated from the one kernel source.
//
// The kernels are written once (Kernels.cs) as OpenCL C / CUDA with a `real` type. The single-precision program (UF_SINGLE)
// is what an FP32-only device runs; this file turns that program into MSL text at run time, so there is no second copy
// of any kernel:
//   1. The platform block of Kernels.Header (the #ifdef UF_OPENCL ... #else CUDA ... #endif part, everything before the
//      comment "One source, two programs") is replaced by a Metal block: real = float, cplx = float2, G = device,
//      LOC = threadgroup, SYNC = threadgroup_barrier, GID / LID / ... from kernel attributes, a precise expm1, and
//      `#pragma METAL fp contract(off)` (the single program's OpenCL FP_CONTRACT OFF: no a * b + c is fused unless written fma).
//   2. The #ifdef / #ifndef UF_SINGLE (and UF_OPENCL / UF_CUDA / UF_METAL) conditionals are resolved here, so the
//      double-only kernels never reach the Metal compiler.
//   3. Each kernel signature is rewritten: pointer parameters get [[buffer(i)]] in order; every scalar parameter is
//      read from one packed argument block (4 bytes each, in parameter order) at buffer index = number of pointers,
//      and shadowed by a local of the same name at the top of the body (so a body may assign it); the thread
//      position attributes are appended.
//
//   static class MetalSource
//     string Generate(string header, string body)       MSL text of the single-precision program
//     string Generate()                                  Generate(Kernels.Header, Kernels.Body)
//     IReadOnlyList<MetalKernelInfo> KernelList(header, body) the kernels found (name as written, buffer count, scalar count)
//     const int MaxBuffers = 31                          Metal's argument table: a kernel above it is refused
//
// Host side of the argument convention: MetalStream.Launch (MetalDevice.cs). Docs: docs/plugins/gpu.md (Metal).

using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace UltrafastEngine.Plugins.Gpu
{
    /// <summary>One kernel of the generated MSL program.</summary>
    public sealed class MetalKernelInfo
    {
        /// <summary>Name as written in the source (for example <c>UF(uf_exp)</c> or <c>uf_lin_c_f32</c>).</summary>
        public string Name;
        public int Buffers, Scalars;
    }

    /// <summary>Generates the Metal Shading Language form of the single-precision kernel program (see the file header).</summary>
    public static class MetalSource
    {
        /// <summary>Buffer slots of Metal's argument table (indices 0 to 30).</summary>
        public const int MaxBuffers = 31;

        /// <summary>The comment that starts the platform-independent part of <see cref="Kernels.Header"/>.</summary>
        public const string HeaderAnchor = "/* One source, two programs";

        /// <summary>The pragma that forbids fusing a * b + c (as OpenCL's FP_CONTRACT OFF in the single program).</summary>
        public const string ContractOff = "#pragma METAL fp contract(off)";

        /// <summary>The Metal platform block: what the #ifdef UF_OPENCL block of the header defines for OpenCL.</summary>
        public const string Platform = @"#include <metal_stdlib>
using namespace metal;
#pragma METAL fp contract(off)
#define UF_METAL 1
#define UF_SINGLE 1
#define KERNEL kernel
#define G device
#define LOC threadgroup
#define GID ((int)uf_gid_)
#define GSZ ((int)uf_gsz_)
#define LID ((int)uf_lid_)
#define LSZ ((int)uf_lsz_)
#define GRP ((int)uf_grp_)
#define NGRP ((int)uf_ngrp_)
#define SYNC() threadgroup_barrier(mem_flags::mem_threadgroup)
#define DEVFN inline
typedef float real;
typedef float2 cplx;
#define C2(a, b) float2((a), (b))
typedef float2 cplxf;
#define F2(a, b) float2((a), (b))
/* MSL has no expm1. |x| < 1/64: the Taylor series to x^5 / 120 (truncation below 1e-9 relative, under the float rounding);
   else Kahan's form, exact to a few ulp with precise exp and log (u - 1 is exact for u near 1, and (u - 1) / log(u) cancels
   the rounding of u). exp(x) - 1 alone would lose all digits for |x| < 1e-7 */
inline float uf_expm1(float x)
{
    if (isnan(x)) return x;
    if (fabs(x) < 0.015625f) return x + x * x * (0.5f + x * (0.16666667f + x * (0.041666668f + x * 0.008333334f)));
    float u = exp(x);
    if (u == 1.0f) return x;
    if (isinf(u)) return u;
    float um1 = u - 1.0f;
    if (um1 == -1.0f) return -1.0f;
    return um1 * (x / log(u));   /* x / log(u) first: um1 * x overflows for x > 84 */
}
#define expm1 uf_expm1
/* MSL has no log1p (used by user expressions): Goldberg's form, as GainCrystal.Log1p */
inline float uf_log1p(float x)
{
    float u = 1.0f + x;
    if (u == 1.0f) return x;
    if (isinf(u)) return log(u);
    return log(u) * (x / (u - 1.0f));
}
#define log1p uf_log1p
";

        private static readonly Dictionary<string, bool> Defines = new Dictionary<string, bool>(StringComparer.Ordinal)
        {
            { "UF_SINGLE", true }, { "UF_METAL", true }, { "UF_OPENCL", false }, { "UF_CUDA", false }
        };

        /// <summary>The MSL program of <see cref="Kernels.Header"/> + <see cref="Kernels.Body"/>.</summary>
        public static string Generate() => Generate(Kernels.Header, Kernels.Body);

        /// <summary>The MSL program of a header (with the OpenCL / CUDA platform block before <see cref="HeaderAnchor"/>) and a body.</summary>
        public static string Generate(string header, string body)
        {
            int a = header.IndexOf(HeaderAnchor, StringComparison.Ordinal);
            if (a < 0) throw new GpuException("Metal: the kernel header has no '" + HeaderAnchor + "' comment; the generator cannot find where the platform block ends");
            string src = Resolve(header.Substring(a) + "\n" + body);
            var sb = new StringBuilder(Platform.Length + src.Length + 8192);
            sb.Append(Platform).Append('\n');
            sb.Append(RewriteKernels(src, null));
            return sb.ToString();
        }

        /// <summary>The kernels of a generated program.</summary>
        public static IReadOnlyList<MetalKernelInfo> KernelList(string header, string body)
        {
            int a = header.IndexOf(HeaderAnchor, StringComparison.Ordinal);
            if (a < 0) throw new GpuException("Metal: the kernel header has no '" + HeaderAnchor + "' comment");
            var list = new List<MetalKernelInfo>();
            RewriteKernels(Resolve(header.Substring(a) + "\n" + body), list);
            return list;
        }

        /// <summary>Resolves #ifdef / #ifndef / #else / #endif of the known macros (<see cref="Defines"/>); other conditionals
        /// are kept as they are (with their lines) for the Metal compiler.</summary>
        internal static string Resolve(string src)
        {
            var lines = src.Replace("\r\n", "\n").Split('\n');
            var sb = new StringBuilder(src.Length);
            // stack of (known, active-before, taking): known = a conditional this function resolves
            var stack = new Stack<(bool known, bool outer, bool take)>();
            bool active = true;
            foreach (var raw in lines)
            {
                string t = raw.TrimStart();
                if (t.StartsWith("#ifdef ", StringComparison.Ordinal) || t.StartsWith("#ifndef ", StringComparison.Ordinal))
                {
                    bool neg = t.StartsWith("#ifndef", StringComparison.Ordinal);
                    string name = t.Substring(neg ? 8 : 7).Trim();
                    int sp = name.IndexOfAny(new[] { ' ', '\t', '/' }); if (sp > 0) name = name.Substring(0, sp);
                    if (Defines.TryGetValue(name, out bool def))
                    {
                        bool take = neg ? !def : def;
                        stack.Push((true, active, take));
                        active = active && take;
                        continue;
                    }
                    stack.Push((false, active, true));
                    if (active) sb.Append(raw).Append('\n');
                    continue;
                }
                if (t.StartsWith("#if", StringComparison.Ordinal))
                {
                    stack.Push((false, active, true));
                    if (active) sb.Append(raw).Append('\n');
                    continue;
                }
                if (t.StartsWith("#else", StringComparison.Ordinal) || t.StartsWith("#elif", StringComparison.Ordinal))
                {
                    if (stack.Count == 0) throw new GpuException("Metal: #else without #if in the kernel source");
                    var top = stack.Peek();
                    if (top.known)
                    {
                        if (t.StartsWith("#elif", StringComparison.Ordinal)) throw new GpuException("Metal: #elif after #ifdef " + "of a known macro is not supported by the generator");
                        stack.Pop(); stack.Push((true, top.outer, !top.take));
                        active = top.outer && !top.take;
                        continue;
                    }
                    if (top.outer) sb.Append(raw).Append('\n');
                    continue;
                }
                if (t.StartsWith("#endif", StringComparison.Ordinal))
                {
                    if (stack.Count == 0) throw new GpuException("Metal: #endif without #if in the kernel source");
                    var top = stack.Pop();
                    active = top.outer;
                    if (!top.known && active) sb.Append(raw).Append('\n');
                    continue;
                }
                if (active) sb.Append(raw).Append('\n');
            }
            if (stack.Count != 0) throw new GpuException("Metal: unterminated #if in the kernel source");
            return sb.ToString();
        }

        private static readonly Regex KernelStart = new Regex(@"\bKERNEL\s+void\s+(UF\(\s*\w+\s*\)|\w+)\s*\(", RegexOptions.Compiled);

        private static string RewriteKernels(string src, List<MetalKernelInfo> found)
        {
            var sb = new StringBuilder(src.Length + 4096);
            int pos = 0;
            foreach (Match m in KernelStart.Matches(src))
            {
                if (m.Index < pos) continue;
                int open = m.Index + m.Length;   // just after '('
                int close = Matching(src, open - 1, '(', ')');
                int brace = src.IndexOf('{', close);
                if (brace < 0) throw new GpuException("Metal: kernel " + m.Groups[1].Value + " has no body");
                var parms = SplitParams(src.Substring(open, close - open));
                var sig = new StringBuilder();
                var prologue = new StringBuilder();
                int nb = 0, ns = 0, off = 0;
                var scalars = new List<(string type, string name, int off)>();
                foreach (var p in parms)
                {
                    if (p.IndexOf('*') >= 0)
                    {
                        if (sig.Length > 0) sig.Append(", ");
                        sig.Append(p).Append(" [[buffer(").Append(nb++).Append(")]]");
                        continue;
                    }
                    var (type, name) = TypeAndName(p, m.Groups[1].Value);
                    int size = type == "double" || type == "long" || type == "ulong" ? 8 : 4;
                    off = (off + size - 1) / size * size;
                    scalars.Add((type, name, off));
                    off += size; ns++;
                }
                if (scalars.Count > 0)
                {
                    if (sig.Length > 0) sig.Append(", ");
                    sig.Append("constant uchar* uf_args_ [[buffer(").Append(nb).Append(")]]");
                    foreach (var (type, name, o) in scalars)
                        prologue.Append("    ").Append(type).Append(' ').Append(name).Append(" = *((constant ").Append(type).Append("*)(uf_args_ + ").Append(o).Append("));\n");
                }
                int slots = nb + (scalars.Count > 0 ? 1 : 0);
                if (slots > MaxBuffers) throw new GpuException("Metal: kernel " + m.Groups[1].Value + " needs " + slots + " argument slots (Metal has " + MaxBuffers + ")");
                if (sig.Length > 0) sig.Append(", ");
                sig.Append("uint uf_gid_ [[thread_position_in_grid]], uint uf_gsz_ [[threads_per_grid]], uint uf_lid_ [[thread_position_in_threadgroup]], ")
                   .Append("uint uf_lsz_ [[threads_per_threadgroup]], uint uf_grp_ [[threadgroup_position_in_grid]], uint uf_ngrp_ [[threadgroups_per_grid]]");
                sb.Append(src, pos, m.Index - pos);
                sb.Append("KERNEL void ").Append(m.Groups[1].Value).Append('(').Append(sig).Append(')');
                sb.Append(src, close + 1, brace + 1 - (close + 1));   // whitespace up to and including '{'
                sb.Append('\n').Append(prologue);
                pos = brace + 1;
                found?.Add(new MetalKernelInfo { Name = m.Groups[1].Value, Buffers = nb, Scalars = ns });
            }
            sb.Append(src, pos, src.Length - pos);
            return sb.ToString();
        }

        private static int Matching(string s, int openAt, char open, char close)
        {
            int d = 0;
            for (int i = openAt; i < s.Length; i++)
            {
                if (s[i] == open) d++;
                else if (s[i] == close && --d == 0) return i;
            }
            throw new GpuException("Metal: unbalanced '" + open + "' in the kernel source");
        }

        private static List<string> SplitParams(string s)
        {
            var r = new List<string>();
            int d = 0, start = 0;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '(') d++;
                else if (c == ')') d--;
                else if (c == ',' && d == 0) { r.Add(Clean(s.Substring(start, i - start))); start = i + 1; }
            }
            var last = Clean(s.Substring(start));
            if (last.Length > 0 && last != "void") r.Add(last);
            return r;
        }

        private static string Clean(string p) => Regex.Replace(p, @"\s+", " ").Trim();

        private static (string type, string name) TypeAndName(string p, string kernel)
        {
            var parts = p.Split(' ');
            if (parts.Length < 2) throw new GpuException("Metal: cannot read the parameter '" + p + "' of kernel " + kernel);
            string name = parts[parts.Length - 1];
            string type = string.Join(" ", parts, 0, parts.Length - 1).Replace("const ", "").Trim();
            return (type, name);
        }
    }
}
