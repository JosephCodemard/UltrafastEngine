// ThreadScratch.cs -- the rule for a buffer kept in a [ThreadStatic] field between calls (cartesian transforms, radial matrix product,
// Accelerate 2-D FFT). A pool thread lives as long as the process, so a strongly held buffer of a large transverse grid would stay in
// memory after the run (a 2048 x 1280 grid: hundreds of MB per thread). ThreadScratch: Take(ref strong, ref weak), Return(buffer, bytes, ...).
using System;

namespace UltrafastEngine.Numerics
{
    internal static class ThreadScratch
    {
        /// <summary>Buffers up to this size are kept strongly; larger ones only weakly (reused until the next full collection).</summary>
        public const long StrongLimitBytes = 4L << 20;

        /// <summary>The cached buffer, or null. It is removed from the fields while in use, so a re-entrant call gets its own.</summary>
        public static T Take<T>(ref T strong, ref WeakReference<T> weak) where T : class
        {
            var b = strong; strong = null;
            if (b == null && weak != null) weak.TryGetTarget(out b);
            weak?.SetTarget(null);
            return b;
        }

        public static void Return<T>(T buffer, long bytes, ref T strong, ref WeakReference<T> weak) where T : class
        {
            if (bytes <= StrongLimitBytes) { strong = buffer; return; }
            if (weak == null) weak = new WeakReference<T>(buffer); else weak.SetTarget(buffer);
        }
    }
}
