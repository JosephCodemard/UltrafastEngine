using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;

namespace UltrafastEngine.Tests
{
    /// <summary>Marks a public static or instance method with no parameters as a test.</summary>
    [AttributeUsage(AttributeTargets.Method)]
    public sealed class TestAttribute : Attribute
    {
        public string Category { get; set; } = "unit";
        public bool Slow { get; set; }
        /// <summary>What the result is checked against when that is outside the engine: an analytic result, a published
        /// value or another code (with the citation). Empty for behaviour and consistency tests. Listed in the generated
        /// validation matrix (docs/reference/validation-matrix.md).</summary>
        public string Reference { get; set; }
        /// <summary>The agreement required, in words (e.g. "1 % of the peak"), when it is not one relative tolerance.</summary>
        public string Tolerance { get; set; }
    }

    /// <summary>The area a test class covers, as the validation matrix names it.</summary>
    [AttributeUsage(AttributeTargets.Class)]
    public sealed class TestAreaAttribute : Attribute
    {
        public string Name { get; }
        public TestAreaAttribute(string name) { Name = name; }
    }

    public sealed class AssertionException : Exception { public AssertionException(string m) : base(m) { } }
    public sealed class SkipException : Exception { public SkipException(string m) : base(m) { } }

    public static class Assert
    {
        public static void True(bool c, string msg = "condition was false") { if (!c) throw new AssertionException(msg); }
        public static void False(bool c, string msg = "condition was true") { if (c) throw new AssertionException(msg); }
        public static void Equal<T>(T expected, T actual, string what = "value")
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual)) throw new AssertionException(what + ": expected " + expected + ", got " + actual);
        }
        /// <summary>|actual - expected| &lt;= absTol + relTol*|expected|. A NaN value or tolerance fails (also NaN against NaN: use
        /// <see cref="NaN"/> when NaN is the expected result); an infinity passes only against the same infinity.</summary>
        public static void Close(double expected, double actual, double relTol, double absTol = 0, string what = "value")
        {
            bool ok = double.IsInfinity(expected) || double.IsInfinity(actual) ? actual == expected
                : Math.Abs(actual - expected) <= absTol + relTol * Math.Abs(expected);   // false for any NaN
            if (!ok)
                throw new AssertionException(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "{0}: expected {1:G6}, got {2:G6} (rel err {3:G3}, tol {4:G3}{5})", what, expected, actual,
                    expected != 0 ? Math.Abs(actual - expected) / Math.Abs(expected) : double.NaN, relTol, absTol > 0 ? " + abs " + absTol.ToString("G3") : ""));
        }
        public static void NaN(double actual, string what = "value") { if (!double.IsNaN(actual)) throw new AssertionException(what + ": expected NaN, got " + actual.ToString("G6")); }
        public static void Less(double a, double b, string what = "value") { if (!(a < b)) throw new AssertionException(what + ": expected " + a.ToString("G6") + " < " + b.ToString("G6")); }
        public static void Greater(double a, double b, string what = "value") { if (!(a > b)) throw new AssertionException(what + ": expected " + a.ToString("G6") + " > " + b.ToString("G6")); }
        public static void Throws<TEx>(Action a, string what = "action") where TEx : Exception
        {
            try { a(); } catch (TEx) { return; } catch (Exception ex) { throw new AssertionException(what + ": expected " + typeof(TEx).Name + ", got " + ex.GetType().Name + ": " + ex.Message); }
            throw new AssertionException(what + ": expected " + typeof(TEx).Name + ", nothing thrown");
        }
        public static void Skip(string why) => throw new SkipException(why);
    }

    public static class Program
    {
        /// <summary>Parses "i/n" (1 &lt;= i &lt;= n) for <c>--shard i/n</c>.</summary>
        public static bool TryParseShard(string text, out int index, out int count)
        {
            index = 0; count = 0;
            var p = (text ?? "").Split('/');
            return p.Length == 2 && int.TryParse(p[0], out index) && int.TryParse(p[1], out count) && count >= 1 && index >= 1 && index <= count;
        }

        /// <summary>The zero-based shard (0 .. count-1) a test belongs to: FNV-1a of "Class.Method", so the assignment is
        /// the same on every platform and run (string.GetHashCode is not) and does not move when other tests are added.
        /// The shards partition the test set exactly.</summary>
        public static int ShardOf(string testName, int count)
        {
            uint h = 2166136261;
            foreach (char c in testName) { h ^= c; h *= 16777619; }
            return (int)(h % (uint)count);
        }

        public static int Main(string[] args)
        {
            // tests never read the owner's own material catalogue (~/.ultrafast/materials); the catalogue tests point at temporary folders
            if (Environment.GetEnvironmentVariable("ULTRAFAST_MATERIALS") == null) Environment.SetEnvironmentVariable("ULTRAFAST_MATERIALS", "");
            // the first-party plugins are referenced by this runner: register them in code (as a NativeAOT host would)
            UltrafastEngine.Plugins.PluginManager.Register(new UltrafastEngine.Plugins.Fitting.FittingPlugin());
            UltrafastEngine.Plugins.PluginManager.Register(new UltrafastEngine.Zemax.ZemaxPlugin());
            UltrafastEngine.Plugins.PluginManager.Register(new UltrafastEngine.Plugins.Gpu.GpuPlugin());
            UltrafastEngine.Plugins.PluginManager.Register(new UltrafastEngine.Plugins.Hitran.HitranPlugin());
            UltrafastEngine.Plugins.PluginManager.Register(new UltrafastEngine.Plugins.Ao.AoPlugin());
            UltrafastEngine.Plugins.PluginManager.Register(new UltrafastEngine.Plugins.Twin.TwinPlugin());
            UltrafastEngine.Plugins.PluginManager.Register(new UltrafastEngine.Plugins.Coatings.CoatingsPlugin());
            int mi = Array.IndexOf(args, "--matrix");
            if (mi >= 0)
            {
                string path = mi + 1 < args.Length ? args[mi + 1] : "docs/reference/validation-matrix.md";
                System.IO.File.WriteAllText(path, ValidationMatrix.Markdown());
                Console.WriteLine("wrote " + path);
                return 0;
            }
            int shardArg = Array.IndexOf(args, "--shard");
            var filters = args.Where((a, i) => !a.StartsWith("--") && !(shardArg >= 0 && i == shardArg + 1)).ToArray();
            bool includeSlow = args.Contains("--slow") || filters.Length > 0;
            bool verbose = args.Contains("--verbose");
            var tests = typeof(Program).Assembly.GetTypes()
                .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance))
                .Select(m => (m, a: m.GetCustomAttribute<TestAttribute>()))
                .Where(x => x.a != null)
                .Where(x => filters.Length == 0 || filters.Any(f => (x.m.DeclaringType.Name + "." + x.m.Name).IndexOf(f, StringComparison.OrdinalIgnoreCase) >= 0))
                .OrderBy(x => x.m.DeclaringType.Name).ThenBy(x => x.m.Name)
                .ToList();
            int si = Array.IndexOf(args, "--shard");
            if (si >= 0)
            {
                if (si + 1 >= args.Length || !TryParseShard(args[si + 1], out int shardIndex, out int shardCount))
                { Console.WriteLine("--shard needs i/n with 1 <= i <= n, e.g. --shard 2/5"); return 2; }
                tests = tests.Where(x => ShardOf(x.m.DeclaringType.Name + "." + x.m.Name, shardCount) == shardIndex - 1).ToList();
                Console.WriteLine("shard " + shardIndex + "/" + shardCount);
            }
            if (args.Contains("--list")) { foreach (var (m, a) in tests) Console.WriteLine("TEST " + m.DeclaringType.Name + "." + m.Name); return 0; }
            int pass = 0, fail = 0, skip = 0;
            var failures = new List<string>();
            Console.WriteLine("UltrafastEngine tests (" + (Environment.Version) + ", " + tests.Count + " selected)");
            foreach (var (m, a) in tests)
            {
                string name = m.DeclaringType.Name + "." + m.Name;
                if (a.Slow && !includeSlow) { skip++; Console.WriteLine("  SKIP  " + name + " (slow; run with --slow)"); continue; }
                var sw = Stopwatch.StartNew();
                try
                {
                    object inst = m.IsStatic ? null : Activator.CreateInstance(m.DeclaringType);
                    m.Invoke(inst, null);
                    pass++;
                    Console.WriteLine(string.Format("  PASS  {0} ({1:F2} s)", name, sw.Elapsed.TotalSeconds));
                }
                catch (TargetInvocationException tie) when (tie.InnerException is SkipException se)
                {
                    skip++; Console.WriteLine("  SKIP  " + name + ": " + se.Message);
                }
                catch (TargetInvocationException tie)
                {
                    fail++;
                    var ex = tie.InnerException ?? tie;
                    string msg = ex is AssertionException ? ex.Message : ex.GetType().Name + ": " + ex.Message + (verbose ? "\n" + ex.StackTrace : "");
                    failures.Add(name + ": " + msg);
                    Console.WriteLine("  FAIL  " + name + ": " + msg);
                }
            }
            Console.WriteLine();
            Console.WriteLine(string.Format("{0} passed, {1} failed, {2} skipped", pass, fail, skip));
            foreach (var f in failures) Console.WriteLine("  - " + f);
            return fail == 0 ? 0 : 1;
        }
    }
}
