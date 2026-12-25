// WarmStartCache.cs -- content-keyed cache of fit evaluations (WP MD1a).
//
// A fit evaluation runs one condition's simulation and keeps the residual vector of its measured data. The residuals are a pure function of
// the system and run the compiler receives and of the data files they name, so the cache key is a SHA-256 hash of exactly that content:
// the system JSON and run JSON after the fit's parameter values and the condition's "set" paths were written into them (that is what is
// compiled), the bytes of every data file a string of those documents names, the condition weight, the resolved compute back-end and
// the engine version. A hit returns the numbers a cold run would compute, so a warm fit equals a cold one. The cache is process-wide,
// shared by successive fits (a re-fit with another estimator, a changed start, constraint rounds, a Python loop over fits), and bounded:
// least recently used entries are dropped above a byte limit.
//
// Not keyed: models registered by plugins under the same name with different behaviour in one process (restart the process, or call
// WarmStartCache.Shared.Clear()).
// Not used: a fit whose system or run refers to a callback (a model function, a callback model or signal, a user element) runs every evaluation
// with the note "callback: not cached" (core Engine/CallbackUse.cs): user code may give other values for the same JSON.
//
// Classes: WarmStartCache (Shared, Key, TryGet, Put, Clear, Configure, Count, Bytes, Hits, Misses)
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UltrafastEngine.Numerics;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Plugins.Fitting
{
    /// <summary>Bounded least-recently-used cache from a content hash to a residual vector (see the file header).</summary>
    public sealed class WarmStartCache
    {
        /// <summary>The process-wide cache the fit uses.</summary>
        public static readonly WarmStartCache Shared = new WarmStartCache(64L << 20);

        private readonly object _lock = new object();
        private readonly Dictionary<string, LinkedListNode<KeyValuePair<string, double[]>>> _map = new Dictionary<string, LinkedListNode<KeyValuePair<string, double[]>>>();
        private readonly LinkedList<KeyValuePair<string, double[]>> _order = new LinkedList<KeyValuePair<string, double[]>>();
        private long _bytes;

        public WarmStartCache(long maxBytes) { MaxBytes = maxBytes; }

        /// <summary>Largest total size of the stored vectors, in bytes.</summary>
        public long MaxBytes { get; private set; }
        public int Count { get { lock (_lock) return _map.Count; } }
        public long Bytes { get { lock (_lock) return _bytes; } }
        public long Hits { get; private set; }
        public long Misses { get; private set; }

        /// <summary>Set the size bound (dropping the oldest entries when it shrinks).</summary>
        public void Configure(long maxBytes) { lock (_lock) { MaxBytes = Math.Max(0, maxBytes); Trim(); } }

        public void Clear() { lock (_lock) { _map.Clear(); _order.Clear(); _bytes = 0; Hits = 0; Misses = 0; } }

        public bool TryGet(string key, out double[] data)
        {
            lock (_lock)
            {
                if (_map.TryGetValue(key, out var node)) { _order.Remove(node); _order.AddFirst(node); data = (double[])node.Value.Value.Clone(); Hits++; return true; }
                Misses++; data = null; return false;
            }
        }

        public void Put(string key, double[] data)
        {
            long size = (long)data.Length * 8 + 64;
            lock (_lock)
            {
                if (size > MaxBytes) return;
                if (_map.TryGetValue(key, out var old)) { _order.Remove(old); _bytes -= (long)old.Value.Value.Length * 8 + 64; _map.Remove(key); }
                var node = _order.AddFirst(new KeyValuePair<string, double[]>(key, (double[])data.Clone()));
                _map[key] = node; _bytes += size;
                Trim();
            }
        }

        private void Trim()
        {
            while (_bytes > MaxBytes && _order.Last != null)
            {
                var last = _order.Last; _order.RemoveLast(); _map.Remove(last.Value.Key); _bytes -= (long)last.Value.Value.Length * 8 + 64;
            }
        }

        /// <summary>The content key of one condition evaluation: the documents the compiler receives, the data files they name (resolved against
        /// <paramref name="baseDirs"/>), the condition weight, the resolved back-end and the engine version.</summary>
        public static string Key(JsonObject system, JsonObject run, double weight, params string[] baseDirs)
        {
            using (var sha = SHA256.Create())
            {
                var sb = new StringBuilder();
                sb.Append(system.ToJson(false)).Append('\n').Append(run.ToJson(false)).Append('\n')
                  .Append(weight.ToString("R", CultureInfo.InvariantCulture)).Append('\n')
                  .Append(ComputeBackends.Resolve(run.GetObject("compute")?.GetString("backend", null))).Append('\n')
                  .Append(typeof(JsonObject).Assembly.GetName().Version).Append('\n');
                var seen = new HashSet<string>(StringComparer.Ordinal);
                Files(system, baseDirs, seen, sb); Files(run, baseDirs, seen, sb);
                return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString())));
            }
        }

        private static void Files(JsonValue v, string[] baseDirs, HashSet<string> seen, StringBuilder sb)
        {
            switch (v.Kind)
            {
                case JsonKind.String:
                    var s = v.AsString();
                    if (s.Length == 0 || s.Length > 240 || s.IndexOfAny(new[] { '\n', '\r', '\0', '*', '?', '<', '>', '|' }) >= 0) return;
                    foreach (var d in baseDirs)
                    {
                        string path;
                        try { path = Path.GetFullPath(Path.IsPathRooted(s) ? s : Path.Combine(d ?? ".", s)); } catch (Exception) { continue; }
                        if (!File.Exists(path)) continue;
                        if (seen.Add(path)) sb.Append("file ").Append(path).Append(' ').Append(Digest(path)).Append('\n');
                        break;
                    }
                    break;
                case JsonKind.Array: foreach (var e in v.AsArray()) Files(e, baseDirs, seen, sb); break;
                case JsonKind.Object: foreach (var kv in v.AsObject()) Files(kv.Value, baseDirs, seen, sb); break;
            }
        }

        // content digests of files, remembered by (length, last write time) once the file is older than 3 s, so a data file is read once per change, not per evaluation
        private static readonly Dictionary<string, (long Len, long Ticks, string Hash)> FileMemo = new Dictionary<string, (long, long, string)>();

        private static string Digest(string path)
        {
            var fi = new FileInfo(path);
            // A memo entry is trusted only when the file was last written well before now: a rewrite of the same length inside the
            // timestamp resolution (about 10-16 ms on Windows) leaves (length, time) unchanged, so recent files are always re-read.
            bool settled = DateTime.UtcNow - fi.LastWriteTimeUtc > TimeSpan.FromSeconds(3);
            lock (FileMemo)
                if (settled && FileMemo.TryGetValue(path, out var m) && m.Len == fi.Length && m.Ticks == fi.LastWriteTimeUtc.Ticks) return m.Hash;
            string h;
            try { using (var sha = SHA256.Create()) using (var f = File.OpenRead(path)) h = Convert.ToBase64String(sha.ComputeHash(f)); }
            catch (IOException) { h = "unreadable"; }
            lock (FileMemo) FileMemo[path] = (fi.Length, fi.LastWriteTimeUtc.Ticks, h);
            return h;
        }
    }
}
