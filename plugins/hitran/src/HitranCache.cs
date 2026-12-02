// HitranCache.cs -- the prepared line set of a HITRAN air model and the process-wide caches that let identical air paths share one
// line sum (work package H1: docs/plugins/hitran.md#speed).
//
//   LineSet                          lines prepared for one (gas, T, p, composition, line scale): sorted centres, Voigt prefactors;
//                                    LineSet.Sum(nu, cutoff, dn, alpha) is the line sum (bin-major, parallel over bins, deterministic)
//   HitranCache.Spectrum(lines, cutoffCm1, omega, compute)   Dn and alpha of a line set on an omega axis, computed once per key
//   HitranCache.Prepared(key, make)  the line set of a model spec (key: every input it depends on, line files by path, size and time)
//   HitranCache.Lines(path, min, max) / Partition(path)      parsed files, keyed by path, size and last-write time
//   HitranCache.MaxBytes, Statistics, Clear()               bound (ULTRAFAST_HITRAN_CACHE_MB, default 256; 0 turns every cache off)
//
// The result cache is keyed by the content of the line set (a hash, then an element-wise check), the cutoff and the whole omega axis
// (a hash, then an element-wise check): a changed temperature, pressure, composition, line file, cutoff or grid is a different key,
// and a hash collision can never return a wrong spectrum. Entries are evicted least recently used when their size exceeds MaxBytes.
// An entry's size counts its axis, its two results and the line set it keeps alive.
// Axes shorter than MinPoints (finite-difference probes of the group delay) are not cached: their sum is cheap.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using UltrafastEngine.Numerics;

namespace UltrafastEngine.Plugins.Hitran
{
    /// <summary>
    /// The lines of a HITRAN air model, prepared for one state of the gas (temperature, pressure, composition): centre (cm-1, shifted),
    /// Voigt prefactor <c>n_d S / (gamma_D sqrt(pi))</c> (1/cm per unit of w), 1/gamma_D and gamma_L/gamma_D, sorted by centre.
    /// Immutable; shared between models and runs through <see cref="HitranCache"/>.
    /// </summary>
    public sealed class LineSet
    {
        internal readonly double[] Center, Pref, InvGd, Y;
        public int Count => Center.Length;
        internal readonly ulong Hash;

        internal struct Prepared { public double Center, GammaL, GammaD, Amp; }

        /// <summary>Sorts the lines by centre (the order of the sum) and precomputes the per-line factors.</summary>
        internal LineSet(List<Prepared> lines)
        {
            lines.Sort((a, b) => a.Center.CompareTo(b.Center));
            int n = lines.Count;
            Center = new double[n]; Pref = new double[n]; InvGd = new double[n]; Y = new double[n];
            for (int j = 0; j < n; j++)
            {
                var l = lines[j];
                double invGd = 1.0 / l.GammaD;
                Center[j] = l.Center; InvGd[j] = invGd; Pref[j] = l.Amp * invGd / Math.Sqrt(Math.PI); Y[j] = l.GammaL * invGd;
            }
            ulong h = HitranCache.HashOf(Center, 1469598103934665603UL);
            h = HitranCache.HashOf(Pref, h); h = HitranCache.HashOf(InvGd, h); Hash = HitranCache.HashOf(Y, h);
        }

        /// <summary>Line <paramref name="j"/> (in order of centre): centre (cm-1), Lorentz and Doppler half widths (cm-1) and the integrated
        /// absorption coefficient at the gas state (1/cm x cm-1, i.e. cm-2: number density times line strength).</summary>
        public (double CentreCm1, double GammaLCm1, double GammaDCm1, double StrengthCm2) LineAt(int j)
        {
            double gd = 1.0 / InvGd[j];
            return (Center[j], Y[j] * gd, gd, Pref[j] * gd * Math.Sqrt(Math.PI));
        }

        /// <summary>The same lines (the same object, or equal arrays bit for bit).</summary>
        internal bool SameAs(LineSet o) => ReferenceEquals(this, o) || (o != null && Hash == o.Hash && HitranCache.BitsEqual(Center, o.Center)
            && HitranCache.BitsEqual(Pref, o.Pref) && HitranCache.BitsEqual(InvGd, o.InvGd) && HitranCache.BitsEqual(Y, o.Y));

        /// <summary>Bins below this count are summed on one thread.</summary>
        internal const int ParallelMinBins = 2048;
        private const int Block = 512;

        /// <summary>
        /// The line sum on a wavenumber axis <paramref name="nu"/> (cm-1, any order): <c>alpha += Re q</c> (1/cm), <c>dn += -Im q / (4 pi nu)</c>,
        /// <c>q = Pref w((nu - centre + i gamma_L) / gamma_D)</c>, over the lines with <c>centre - cutoff &lt;= nu &lt; centre + cutoff</c> and
        /// <c>|nu - centre| &lt;= cutoff</c>, in the order of their centres; bins with nu &lt;= 0 stay 0. Each bin is summed by one thread in
        /// line order, so the result does not depend on the number of threads (bit for bit).
        /// </summary>
        internal void Sum(double[] nu, double cutoffCm1, double[] dn, double[] alpha, bool parallel = true)
        {
            int n = nu.Length;
            bool ascending = true;
            for (int i = 1; i < n && ascending; i++) if (!(nu[i] >= nu[i - 1])) ascending = false;
            if (!ascending)
            {
                // sort the bins, sum, scatter back
                var idx = new int[n]; var sorted = new double[n];
                for (int i = 0; i < n; i++) { idx[i] = i; sorted[i] = nu[i]; }
                Array.Sort(sorted, idx);
                var d2 = new double[n]; var a2 = new double[n];
                Sum(sorted, cutoffCm1, d2, a2, parallel);
                for (int i = 0; i < n; i++) { dn[idx[i]] = d2[i]; alpha[idx[i]] = a2[i]; }
                return;
            }
            int blocks = (n + Block - 1) / Block;
            if (parallel && n >= ParallelMinBins && blocks > 1 && ParallelismSettings.MaxDegreeOfParallelism > 1 && Count > 0)
                Parallel.For(0, blocks, new ParallelOptions { MaxDegreeOfParallelism = ParallelismSettings.MaxDegreeOfParallelism },
                    b => SumBins(nu, cutoffCm1, dn, alpha, b * Block, Math.Min(n, (b + 1) * Block)));
            else SumBins(nu, cutoffCm1, dn, alpha, 0, n);
        }

        /// <summary>Bins [b0, b1) of an ascending axis. Two pointers over the sorted centres: lines [lo, hi) are those with
        /// centre + cutoff &gt; nu and centre - cutoff &lt;= nu (both bounds are monotonic in the centre, also after rounding).</summary>
        private void SumBins(double[] nu, double cut, double[] dn, double[] alpha, int b0, int b1)
        {
            int m = Center.Length;
            if (b0 >= b1) return;
            int lo = FirstAbove(Center, cut, nu[b0]), hi = FirstAbove(Center, -cut, nu[b0]);
            for (int i = b0; i < b1; i++)
            {
                double x = nu[i];
                while (lo < m && !(Center[lo] + cut > x)) lo++;
                while (hi < m && !(Center[hi] - cut > x)) hi++;
                if (x <= 0) continue;
                double a = 0, d = 0, den = 4.0 * Math.PI * x;
                for (int j = lo; j < hi; j++)
                {
                    double dx = x - Center[j];
                    if (Math.Abs(dx) > cut) continue;
                    double ig = InvGd[j];
                    Faddeeva.W(dx * ig, Y[j], out double wr, out double wi);
                    double p = Pref[j];
                    a += p * wr;
                    d += -(p * wi) / den;
                }
                alpha[i] = a; dn[i] = d;
            }
        }

        /// <summary>First j with c[j] + offset &gt; v (c ascending).</summary>
        private static int FirstAbove(double[] c, double offset, double v)
        {
            int lo = 0, hi = c.Length;
            while (lo < hi) { int mid = (lo + hi) >> 1; if (c[mid] + offset > v) hi = mid; else lo = mid + 1; }
            return lo;
        }
    }

    /// <summary>
    /// Process-wide caches of the hitran plugin: parsed line and partition files, prepared line sets and line sums on omega axes.
    /// Thread safe; bounded by <see cref="MaxBytes"/> (environment variable ULTRAFAST_HITRAN_CACHE_MB, default 256; 0 turns caching off).
    /// </summary>
    public static class HitranCache
    {
        /// <summary>Snapshot of the counters (since the last <see cref="Clear"/>).</summary>
        public struct Counters
        {
            /// <summary>Line sums served from the cache / computed and stored / computed without caching (short axes, cache off, too big).</summary>
            public long Hits, Misses, Uncached;
            /// <summary>Prepared line sets reused / built; line files parsed.</summary>
            public long PreparedHits, PreparedMisses, FileReads;
            /// <summary>Line-sum results held now and their size.</summary>
            public int Entries; public long Bytes;
        }

        /// <summary>Axes with fewer points are summed directly, never cached.</summary>
        public const int MinPoints = 64;
        private const int MaxPrepared = 8, MaxFiles = 8;

        private static readonly object Gate = new object();
        private static long _maxBytes = FromEnvironment();
        private static long _hits, _misses, _uncached, _prepHits, _prepMisses, _fileReads, _bytes;

        /// <summary>Upper bound (bytes) of the line-sum results kept; 0 turns all hitran caches off. Default: ULTRAFAST_HITRAN_CACHE_MB, else 256 MiB.</summary>
        public static long MaxBytes
        {
            get { lock (Gate) return _maxBytes; }
            set { lock (Gate) { _maxBytes = Math.Max(0, value); EvictLocked(); if (_maxBytes == 0) { _prepared.Clear(); _prepOrder.Clear(); _files.Clear(); _fileOrder.Clear(); } } }
        }

        private static long FromEnvironment()
        {
            var s = Environment.GetEnvironmentVariable("ULTRAFAST_HITRAN_CACHE_MB");
            if (!string.IsNullOrEmpty(s) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double mb) && mb >= 0) return (long)(mb * 1024 * 1024);
            return 256L * 1024 * 1024;
        }

        public static Counters Statistics
        {
            get { lock (Gate) return new Counters { Hits = _hits, Misses = _misses, Uncached = _uncached, PreparedHits = _prepHits, PreparedMisses = _prepMisses, FileReads = _fileReads, Entries = _entries.Count, Bytes = _bytes }; }
        }

        /// <summary>Forget every cached file, line set and result and reset the counters.</summary>
        public static void Clear()
        {
            lock (Gate)
            {
                _entries.Clear(); _lru.Clear(); _prepared.Clear(); _prepOrder.Clear(); _files.Clear(); _fileOrder.Clear();
                _hits = _misses = _uncached = _prepHits = _prepMisses = _fileReads = _bytes = 0;
            }
        }

        // ------------------------------------------------------------------------------------------------ line sums on an axis

        private struct Key : IEquatable<Key>
        {
            public ulong Lines, Grid; public long Cutoff; public int N;
            public bool Equals(Key o) => Lines == o.Lines && Grid == o.Grid && Cutoff == o.Cutoff && N == o.N;
            public override bool Equals(object o) => o is Key k && Equals(k);
            public override int GetHashCode() => unchecked((int)(Lines ^ (Lines >> 32) ^ (Grid * 31) ^ (Grid >> 29) ^ (ulong)Cutoff ^ (ulong)N));
        }

        private sealed class Entry
        {
            public Key Key; public LineSet Lines; public double Cutoff; public double[] Omega; public long Bytes;
            public Lazy<(double[] Dn, double[] Alpha)> Value; public LinkedListNode<Entry> Node;
        }

        private static readonly Dictionary<Key, Entry> _entries = new Dictionary<Key, Entry>();
        private static readonly LinkedList<Entry> _lru = new LinkedList<Entry>();

        /// <summary>The line sum of <paramref name="lines"/> on <paramref name="omega"/> with <paramref name="cutoffCm1"/>: from the cache, or
        /// computed once by <paramref name="compute"/> (concurrent callers of the same key wait for one computation). The arrays returned are
        /// shared: do not modify them.</summary>
        internal static (double[] Dn, double[] Alpha) Spectrum(LineSet lines, double cutoffCm1, double[] omega, Func<(double[], double[])> compute)
        {
            int n = omega.Length;
            long bytes = 3L * n * sizeof(double) + 4L * lines.Count * sizeof(double) + 256;   // the entry keeps its line set alive: counted with it
            Entry e;
            lock (Gate)
            {
                if (n < MinPoints || _maxBytes == 0 || bytes > _maxBytes) { _uncached++; e = null; }
                else
                {
                    var key = new Key { Lines = lines.Hash, Grid = HashOf(omega, 7809847782465536322UL), Cutoff = BitConverter.DoubleToInt64Bits(cutoffCm1), N = n };
                    if (_entries.TryGetValue(key, out e))
                    {
                        if (e.Lines.SameAs(lines) && BitConverter.DoubleToInt64Bits(e.Cutoff) == key.Cutoff && BitsEqual(e.Omega, omega))
                        {
                            _hits++;
                            _lru.Remove(e.Node); _lru.AddFirst(e.Node);
                        }
                        else { _uncached++; e = null; }        // a hash collision: never return another key's result
                    }
                    else
                    {
                        _misses++;
                        e = new Entry { Key = key, Lines = lines, Cutoff = cutoffCm1, Omega = (double[])omega.Clone(), Bytes = bytes };
                        e.Value = new Lazy<(double[], double[])>(compute, LazyThreadSafetyMode.ExecutionAndPublication);
                        e.Node = _lru.AddFirst(e);
                        _entries[key] = e; _bytes += bytes;
                        EvictLocked();
                    }
                }
            }
            if (e == null) return compute();
            try { return e.Value.Value; }
            catch
            {
                lock (Gate) { if (_entries.TryGetValue(e.Key, out var cur) && ReferenceEquals(cur, e)) Remove(e); }
                throw;
            }
        }

        private static void EvictLocked()
        {
            while (_bytes > _maxBytes && _lru.Last != null) Remove(_lru.Last.Value);
        }

        private static void Remove(Entry e)
        {
            _entries.Remove(e.Key); _lru.Remove(e.Node); _bytes -= e.Bytes;
        }

        // ------------------------------------------------------------------------------------------------ prepared line sets and files

        private static readonly Dictionary<string, object> _prepared = new Dictionary<string, object>(StringComparer.Ordinal);
        private static readonly Queue<string> _prepOrder = new Queue<string>();
        private static readonly Dictionary<string, object> _files = new Dictionary<string, object>(StringComparer.Ordinal);
        private static readonly Queue<string> _fileOrder = new Queue<string>();

        /// <summary>The object for <paramref name="key"/> (a string of every input it depends on), made once by <paramref name="make"/>.
        /// At most 8 are kept (oldest dropped first).</summary>
        internal static T Prepared<T>(string key, Func<T> make) where T : class
        {
            lock (Gate)
            {
                if (_maxBytes > 0 && _prepared.TryGetValue(key, out var o)) { _prepHits++; return (T)o; }
                _prepMisses++;
            }
            var v = make();
            lock (Gate) { if (_maxBytes > 0) Put(_prepared, _prepOrder, key, v, MaxPrepared); }
            return v;
        }

        /// <summary>Path, size and last-write time of a file: what a cached copy of it is valid for.</summary>
        internal static string Identity(string path)
        {
            var fi = new FileInfo(path);
            return fi.FullName + "|" + fi.Length.ToString(CultureInfo.InvariantCulture) + "|" + fi.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>The lines of a file between min and max (cm-1), parsed once per (path, size, last-write time, range).</summary>
        internal static List<HitranLine> Lines(string path, double minCm1, double maxCm1)
        {
            string key = "lines|" + Identity(path) + "|" + R(minCm1) + "|" + R(maxCm1);
            return CachedFile(key, () => HitranFile.Read(path, minCm1, maxCm1));
        }

        /// <summary>The partition sums of a file, parsed once per (path, size, last-write time).</summary>
        internal static Dictionary<int, PartitionTable> Partition(string path) => CachedFile("partition|" + Identity(path), () => PartitionTable.Read(path));

        private static T CachedFile<T>(string key, Func<T> read) where T : class
        {
            lock (Gate) { if (_maxBytes > 0 && _files.TryGetValue(key, out var o)) return (T)o; }
            var v = read();
            lock (Gate) { _fileReads++; if (_maxBytes > 0) Put(_files, _fileOrder, key, v, MaxFiles); }
            return v;
        }

        private static void Put(Dictionary<string, object> d, Queue<string> order, string key, object v, int max)
        {
            if (d.ContainsKey(key)) { d[key] = v; return; }
            d[key] = v; order.Enqueue(key);
            while (order.Count > max) d.Remove(order.Dequeue());
        }

        internal static string R(double v) => v.ToString("R", CultureInfo.InvariantCulture);

        // ------------------------------------------------------------------------------------------------ hashing

        internal static ulong HashOf(double[] a, ulong h)
        {
            unchecked
            {
                for (int i = 0; i < a.Length; i++)
                {
                    h ^= (ulong)BitConverter.DoubleToInt64Bits(a[i]);
                    h *= 1099511628211UL;
                    h ^= h >> 29;
                }
                return h ^ (ulong)a.Length;
            }
        }

        internal static bool BitsEqual(double[] a, double[] b)
        {
            if (ReferenceEquals(a, b)) return true;
            if (a == null || b == null || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (BitConverter.DoubleToInt64Bits(a[i]) != BitConverter.DoubleToInt64Bits(b[i])) return false;
            return true;
        }
    }
}
