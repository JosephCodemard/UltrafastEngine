// HitranSpeedTests.cs -- speed and caching of the hitran plugin's line sum (work package H1).
//
//   always-on: the bin-major parallel line sum against a line-by-line reference loop and against itself on one thread (bit for bit),
//   cached against uncached results (bit for bit), sharing between models, invalidation by every input, the byte bound, one computation
//   for many threads, a multipass cell with the cache on and off (identical fields). Synthetic lines in HITRAN format; no HITRAN data.
//   HitranSpeedTests.Benchmark_RealLines_...   opt-in timing table (ULTRAFAST_HITRAN_BENCH=1, real HITRAN data in ULTRAFAST_HITRAN_DIR or
//                                              ~/.ultrafast/hitran); prints the rows quoted in docs/plugins/hitran.md#speed
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using UltrafastEngine.Models;
using UltrafastEngine.Plugins.Hitran;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("HITRAN plugin: speed and caching of the line sum")]
    public class HitranSpeedTests
    {
        private const double Lam = 1030e-9;

        private static double[] Axis(int n, double windowS, double lambdaM)
        {
            double w0 = W(lambdaM), dw = 2 * Math.PI / windowS; var o = new double[n];
            for (int i = 0; i < n; i++) o[i] = w0 + (i - n / 2) * dw;
            return o;
        }

        private static SystemDescription Cell(JsonObject environment, int passes, double lengthM, JsonObject gapAir)
        {
            var els = new List<JsonValue>();
            for (int k = 0; k < passes; k++)
            {
                var g = O("id", "g" + k, "type", "gap", "lengthM", lengthM);
                if (gapAir != null) g.Set("air", gapAir);
                els.Add(g);
            }
            var o = O("format", "ultrafast-system", "version", 2, "name", "cell", "environment", environment);
            o.Set("elements", new JsonArray(els.ToArray()));
            return SystemDescription.FromJson(o);
        }

        private static RunResult Go(SystemDescription s, JsonObject grid)
        {
            var o = O("format", "ultrafast-run", "version", 2);
            o.Set("pulse", Gauss(Lam, 100e-15, 1e-6));
            o.Set("grid", grid);
            return Simulation.Run(s, Specs.RunSpec.FromJson(o));
        }

        private static double OmegaOfCm1(double nu) => 2 * Math.PI * C * 100.0 * nu;

        /// <summary>Synthetic water lines around 1030 nm (seeded): strengths 1e-24..1e-21, widths, E'', shifts as in HITRAN.</summary>
        private static List<HitranLine> SyntheticLines(int count, int seed = 7, double lo = 9500, double hi = 9900)
        {
            var rng = new Random(seed); var l = new List<HitranLine>();
            for (int k = 0; k < count; k++)
                l.Add(new HitranLine { Molecule = 1, Isotopologue = 1 + rng.Next(4), NuCm1 = lo + (hi - lo) * rng.NextDouble(), S = Math.Pow(10, -24 + 3 * rng.NextDouble()),
                    GammaAir = 0.02 + 0.08 * rng.NextDouble(), GammaSelf = 0.2 + 0.3 * rng.NextDouble(), ElowerCm1 = 2000 * rng.NextDouble(), NAir = 0.3 + 0.5 * rng.NextDouble(), DeltaAir = -0.02 * rng.NextDouble() });
            return l;
        }

        private static HitranAirIndex Model(List<HitranLine> lines, double temperatureK = 296, double pressurePa = 101325, double cutoffCm1 = 5)
            => new HitranAirIndex(null, temperatureK, pressurePa, new[] { new GasSpecies { Name = "H2O", Lines = lines, MoleFraction = 0.01, PartitionExponent = 1.5 } }, cutoffCm1);

        private static bool BitsEqual(double[] a, double[] b) => a.Length == b.Length && a.Zip(b, (x, y) => BitConverter.DoubleToInt64Bits(x) == BitConverter.DoubleToInt64Bits(y)).All(e => e);

        private static string WriteFile(List<HitranLine> lines, string dir, string name = "H2O.par")
        {
            string path = Path.Combine(dir, name);
            File.WriteAllLines(path, lines.Select(HitranFile.FormatPar));
            return path;
        }

        private static string TempDir() { string d = Path.Combine(Path.GetTempPath(), "uf_hit_" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(d); return d; }

        private static HitranAirIndex FromSpec(JsonObject j) => HitranAirIndex.FromSpec(new ModelSpec("hitran", j, ModelSource.SystemData, "test"));

        /// <summary>The bin-major sum (two pointers over the sorted centres, one thread per block of bins) against the plain loop over lines
        /// of the earlier implementation, written out here: alpha += Re q, dn -= Im q / (4 pi nu), q = Pref w(z), lines within the cutoff.</summary>
        [Test(Reference = "line-by-line reference loop (the pre-H1 implementation)", Tolerance = "bit for bit")]
        public void LineSum_BinMajorAndParallel_EqualsTheLineByLineLoop_BitForBit()
        {
            var m = Model(SyntheticLines(3000));
            var omega = Axis(16384, 1e-9, Lam);                 // 9435-9981 cm-1 (step 0.033 cm-1): lines inside and across both ends
            var L = m.Lines; double cut = m.CutoffCm1; int n = omega.Length;
            double k = 1.0 / (2.0 * Math.PI * C * 100.0); var nu = omega.Select(w => w * k).ToArray();   // as the plugin converts
            var dn = new double[n]; var alpha = new double[n];
            for (int j = 0; j < L.Count; j++)
                for (int i = 0; i < n; i++)
                {
                    double d = nu[i] - L.Center[j];
                    if (!(nu[i] >= L.Center[j] - cut) || !(nu[i] < L.Center[j] + cut) || Math.Abs(d) > cut || nu[i] <= 0) continue;
                    var q = L.Pref[j] * Faddeeva.W(new Complex(d * L.InvGd[j], L.Y[j]));
                    alpha[i] += q.Real; dn[i] += -q.Imaginary / (4.0 * Math.PI * nu[i]);
                }
            for (int i = 0; i < n; i++) alpha[i] *= 100.0;
            var par = m.ComputeUncached(omega, true); var one = m.ComputeUncached(omega, false);
            Assert.Greater(alpha.Count(a => a > 0), n / 2, "the lines cover the axis");
            Assert.True(BitsEqual(alpha, par.AlphaPerM) && BitsEqual(dn, par.Dn), "parallel bin-major sum = line-by-line loop, bit for bit");
            Assert.True(BitsEqual(par.AlphaPerM, one.AlphaPerM) && BitsEqual(par.Dn, one.Dn), "all threads = one thread, bit for bit");
        }

        [Test]
        public void LineSum_OnAnUnsortedAxis_EqualsTheSortedAxisPermuted()
        {
            var m = Model(SyntheticLines(500));
            var omega = Axis(4096, 10e-12, Lam);
            var perm = Enumerable.Range(0, omega.Length).OrderBy(i => (i * 7919) % omega.Length).ToArray();
            var shuffled = perm.Select(i => omega[i]).ToArray();
            var a = m.ComputeUncached(omega); var b = m.ComputeUncached(shuffled);
            Assert.True(perm.Select((src, k) => BitConverter.DoubleToInt64Bits(a.AlphaPerM[src]) == BitConverter.DoubleToInt64Bits(b.AlphaPerM[k]) && BitConverter.DoubleToInt64Bits(a.Dn[src]) == BitConverter.DoubleToInt64Bits(b.Dn[k])).All(e => e),
                "the same value at every frequency, in the caller's order");
        }

        [Test]
        public void Cache_ReturnsTheUncachedResult_BitForBit_AndCopies()
        {
            HitranCache.Clear();
            var m = Model(SyntheticLines(800));
            var omega = Axis(8192, 10e-12, Lam);
            var first = m.Compute(omega); var second = m.Compute(omega); var plain = m.ComputeUncached(omega);
            var st = HitranCache.Statistics;
            Assert.Equal(1L, st.Misses, "computed once"); Assert.Equal(1L, st.Hits, "then served from the cache");
            Assert.True(BitsEqual(plain.AlphaPerM, second.AlphaPerM) && BitsEqual(plain.Dn, second.Dn), "cached = uncached, bit for bit");
            first.AlphaPerM[100] = -1;
            Assert.True(BitsEqual(plain.AlphaPerM, m.Compute(omega).AlphaPerM), "Compute returns a copy: changing it does not change the cache");
            var n = new double[omega.Length]; var a = new double[omega.Length];
            ((UltrafastEngine.Models.IRefractiveIndex)m).Evaluate(omega, n); ((UltrafastEngine.Models.IAttenuation)m).Evaluate(omega, a);
            Assert.True(BitsEqual(plain.AlphaPerM, a), "IAttenuation.Evaluate = the line sum");
            Assert.True(n.Select((v, i) => v == 1.0 + plain.Dn[i]).All(e => e), "IRefractiveIndex.Evaluate = 1 + Dn (baseIndex vacuum)");
        }

        /// <summary>The multipass case: every gap builds its own model from the same air; the files are read once, the lines prepared
        /// once and the sum on an axis done once. A changed input of any kind is a new key.</summary>
        [Test]
        public void Cache_ModelsOfTheSameAir_ShareTheWork_AndEveryChangedInputIsANewKey()
        {
            string dir = TempDir();
            try
            {
                var lines = SyntheticLines(400);
                string file = WriteFile(lines, dir);
                Func<double, double, double, double, JsonObject> air = (tC, p, rh, cut) => O("kind", "hitran", "temperatureC", tC, "pressurePa", p, "humidity", rh, "cutoffCm1", cut,
                    "baseIndex", "vacuum", "species", O("H2O", file), "rangeCm1", new[] { 9000.0, 10500.0 });
                var omega = Axis(4096, 10e-12, Lam);
                HitranCache.Clear();
                var a = FromSpec(air(20, 101325, 0.5, 5)).Compute(omega);
                var b = FromSpec(air(20, 101325, 0.5, 5)).Compute(omega);
                var st = HitranCache.Statistics;
                Assert.Equal(1L, st.FileReads, "the line file is read once"); Assert.Equal(1L, st.PreparedHits, "the second model reuses the prepared lines");
                Assert.Equal(1L, st.Misses, "one line sum"); Assert.Equal(1L, st.Hits, "the second gap's sum comes from the cache");
                Assert.True(BitsEqual(a.AlphaPerM, b.AlphaPerM), "the same result");

                // every input the result depends on is part of the key: a changed one is a miss and gives the uncached value
                void Changed(string what, HitranAirIndex m, double[] ax, bool differs = true)
                {
                    long before = HitranCache.Statistics.Misses;
                    var r = m.Compute(ax); var u = m.ComputeUncached(ax);
                    Assert.Equal(before + 1, HitranCache.Statistics.Misses, what + ": a new line sum");
                    Assert.True(BitsEqual(u.AlphaPerM, r.AlphaPerM) && BitsEqual(u.Dn, r.Dn), what + ": cached = uncached");
                    if (differs) Assert.False(BitsEqual(a.AlphaPerM, r.AlphaPerM), what + ": the result changes");
                }
                Changed("temperature", FromSpec(air(25, 101325, 0.5, 5)), omega);
                Changed("pressure", FromSpec(air(20, 90000, 0.5, 5)), omega);
                Changed("humidity (composition)", FromSpec(air(20, 101325, 0.6, 5)), omega);
                Changed("cutoff", FromSpec(air(20, 101325, 0.5, 4)), omega);
                // a grid with the same size and end points (the key of the earlier per-model cache) but one interior frequency moved
                var moved = (double[])omega.Clone(); moved[2048] += 0.25 * (omega[2049] - omega[2048]);
                Changed("one interior grid point", FromSpec(air(20, 101325, 0.5, 5)), moved);
                // the line file rewritten (the time stamp set explicitly: file systems differ in resolution)
                var stronger = lines.Select(l => { l.S *= 2; return l; }).ToList();
                WriteFile(stronger, dir); File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(1));
                Changed("rewritten line file", FromSpec(air(20, 101325, 0.5, 5)), omega);
                // a partition file appears next to the line file
                File.WriteAllLines(Path.Combine(dir, "H2O.partition.csv"), new[] { "iso,T,Q" }.Concat(Enumerable.Range(0, 301).SelectMany(i => Enumerable.Range(1, 4).Select(iso => iso + "," + (100 + i) + "," + (0.01 * Math.Pow(100 + i, 1.6)).ToString("R", System.Globalization.CultureInfo.InvariantCulture)))));
                var withQ = FromSpec(air(20, 101325, 0.5, 5));
                Assert.True(withQ.Description.Contains("TIPS"), "the partition file is used");
                Changed("partition file", withQ, omega, differs: true);
                long reads = HitranCache.Statistics.FileReads;
                File.SetLastWriteTimeUtc(Path.Combine(dir, "H2O.partition.csv"), DateTime.UtcNow.AddMinutes(2));
                long prepared = HitranCache.Statistics.PreparedMisses, hits = HitranCache.Statistics.Hits;
                var touched = FromSpec(air(20, 101325, 0.5, 5)).Compute(omega);
                Assert.Equal(reads + 1, HitranCache.Statistics.FileReads, "a touched partition file is read again");
                Assert.Equal(prepared + 1, HitranCache.Statistics.PreparedMisses, "and the lines prepared again");
                Assert.Equal(hits + 1, HitranCache.Statistics.Hits, "same content, same lines: the line sum is found by content");
            }
            finally { Directory.Delete(dir, true); HitranCache.Clear(); }
        }

        [Test]
        public void Cache_StaysWithinItsByteBound_AndShortAxesAreNotCached()
        {
            long keep = HitranCache.MaxBytes;
            try
            {
                var m = Model(SyntheticLines(200));
                long entry = 3L * 4096 * sizeof(double) + 4L * m.LineCount * sizeof(double) + 256;   // axis, results and the line set it keeps alive
                HitranCache.MaxBytes = 3 * entry + 100; HitranCache.Clear();
                for (int k = 0; k < 10; k++) m.Compute(Axis(4096, (10 + k) * 1e-12, Lam));
                var st = HitranCache.Statistics;
                Assert.Equal(3, st.Entries, "three results fit"); Assert.True(st.Bytes <= HitranCache.MaxBytes, "the bound holds: " + st.Bytes + " bytes");
                var last = Axis(4096, 19e-12, Lam);
                Assert.True(BitsEqual(m.ComputeUncached(last).AlphaPerM, m.Compute(last).AlphaPerM), "the newest entry is kept");
                Assert.Equal(1L, HitranCache.Statistics.Hits, "and served");
                m.Compute(Axis(HitranCache.MinPoints - 1, 1e-12, Lam)); m.Compute(Axis(HitranCache.MinPoints - 1, 1e-12, Lam));
                Assert.Equal(2L, HitranCache.Statistics.Uncached, "probes shorter than MinPoints are summed directly");
                HitranCache.MaxBytes = 0;
                Assert.Equal(0, HitranCache.Statistics.Entries, "0 turns the cache off and empties it");
                m.Compute(last); m.Compute(last);
                Assert.Equal(1L, HitranCache.Statistics.Hits, "no hits with the cache off");
            }
            finally { HitranCache.MaxBytes = keep; HitranCache.Clear(); }
        }

        [Test]
        public void Cache_ManyThreadsAskingForOneKey_ComputeItOnce()
        {
            HitranCache.Clear();
            var m = Model(SyntheticLines(2000));
            var omega = Axis(8192, 10e-12, Lam);
            var results = new (double[] Dn, double[] AlphaPerM)[16];
            Parallel.For(0, 16, new ParallelOptions { MaxDegreeOfParallelism = 16 }, k => results[k] = m.Compute(omega));
            var st = HitranCache.Statistics;
            Assert.Equal(1L, st.Misses, "one computation"); Assert.Equal(15L, st.Hits, "fifteen waits for it");
            Assert.True(results.All(r => BitsEqual(r.AlphaPerM, results[0].AlphaPerM) && BitsEqual(r.Dn, results[0].Dn)), "identical results");
            HitranCache.Clear();
        }

        /// <summary>A multipass cell of identical air gaps, each with its own "air" (a model per gap): the run with the cache equals the run
        /// without it bit for bit, and the line sum on each axis is done once for all gaps.</summary>
        [Test]
        public void MultipassCell_WithAndWithoutTheCache_GivesTheSameField()
        {
            string dir = TempDir(); long keep = HitranCache.MaxBytes;
            try
            {
                double nu0 = 1e7 / (Lam * 1e9);
                string file = WriteFile(SyntheticLines(300, 11, nu0 - 60, nu0 + 60), dir);
                var envAir = O("kind", "hitran", "humidity", 0.5, "applyToGaps", true, "species", O("H2O", file), "rangeCm1", new[] { 9000.0, 10500.0 });
                var sys = Cell(O("air", envAir), 8, 0.5, O("humidity", 0.5));
                var grid = O("tail", O("windowS", 2e-10), "snapCarrier", false);
                HitranCache.MaxBytes = 0; HitranCache.Clear();
                var off = Go(sys, grid);
                HitranCache.MaxBytes = keep; HitranCache.Clear();
                var on = Go(sys, grid);
                var st = HitranCache.Statistics;
                Assert.Equal(1L, st.FileReads, "one file read for eight gaps"); Assert.Equal(8L, st.PreparedHits, "the eight gaps reuse the lines prepared for environment.air");
                Assert.Greater(st.Hits, 7, "the gaps after the first take their line sums from the cache");
                Func<RunResult, Complex[]> field = r => r.TailLedger.Composite(r.Output, r.TailAt["end"]).Ax;
                var a = field(off); var b = field(on);
                Assert.True(a.Length == b.Length && a.Zip(b, (x, y) => x == y).All(e => e), "the composite field (main + tail) is the same bit for bit");
                Assert.Less(on.Output.TotalEnergyJ(), 0.999 * on.Input.TotalEnergyJ(), "the lines absorb");
            }
            finally { HitranCache.MaxBytes = keep; HitranCache.Clear(); Directory.Delete(dir, true); }
        }

        private static double Time(Action a) { var sw = Stopwatch.StartNew(); a(); return sw.Elapsed.TotalSeconds; }

        private static void Row(string what, double seconds, string note = "")
        {
            var st = HitranCache.Statistics;
            Console.WriteLine("  bench | {0} | {1:F3} s | cache hits {2}, line sums {3} + {4} uncached | {5}", what, seconds, st.Hits, st.Misses, st.Uncached, note);
        }

        /// <summary>
        /// Opt-in timing (ULTRAFAST_HITRAN_BENCH=1) with the real H2O and CO2 lines of 6500-14000 cm-1 (714-1538 nm) in
        /// ULTRAFAST_HITRAN_DIR or ~/.ultrafast/hitran. Prints one row per case; docs/plugins/hitran.md#speed quotes them.
        /// ULTRAFAST_HITRAN_DUMP=prefix writes the line sums on three axes (prefix.main.bin, .tail.bin, .wide.bin: Dn then alpha, doubles)
        /// to compare implementations bit for bit.
        /// </summary>
        [Test]
        public void Benchmark_RealLines_PrintsTheTimingTable()
        {
            if (Environment.GetEnvironmentVariable("ULTRAFAST_HITRAN_BENCH") != "1") { Assert.Skip("set ULTRAFAST_HITRAN_BENCH=1 (and real lines in ULTRAFAST_HITRAN_DIR)"); return; }
            string dir = Environment.GetEnvironmentVariable("ULTRAFAST_HITRAN_DIR");
            if (string.IsNullOrEmpty(dir)) dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".ultrafast", "hitran");
            if (!File.Exists(Path.Combine(dir, "H2O.csv"))) { Assert.Skip("no H2O.csv in " + dir); return; }
            long keep = HitranCache.MaxBytes;
            try
            {
                Console.WriteLine("  bench: {0} logical processors, {1}", Environment.ProcessorCount, System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription);
                var air = O("kind", "hitran", "temperatureC", 22.0, "humidity", 0.45, "co2ppm", 420.0, "dataDir", dir, "species", O("H2O", true, "CO2", true));
                HitranAirIndex m = null;
                HitranCache.Clear();
                Row("build model (read + prepare)", Time(() => m = HitranAirIndex.FromSpec(new ModelSpec("hitran", air, ModelSource.SystemData, "bench"))), m.LineCount + " lines");
                Row("build again (same air)", Time(() => HitranAirIndex.FromSpec(new ModelSpec("hitran", air, ModelSource.SystemData, "bench"))));
                var main = Axis(4096, 10e-12, Lam); var tail = Axis(262144, 2e-9, Lam);
                Row("line sum N = 4096, 1 thread", Time(() => m.ComputeUncached(main, false)));
                Row("line sum N = 4096, all threads", Time(() => m.ComputeUncached(main)));
                Row("line sum N = 262144, 1 thread", Time(() => m.ComputeUncached(tail, false)));
                Row("line sum N = 262144, all threads", Time(() => m.ComputeUncached(tail)));
                Row("line sum N = 262144, first (cached)", Time(() => m.Compute(tail)));
                Row("line sum N = 262144, again (hit)", Time(() => m.Compute(tail)));
                string dump = Environment.GetEnvironmentVariable("ULTRAFAST_HITRAN_DUMP");
                if (!string.IsNullOrEmpty(dump))
                {
                    var wide = Axis(65536, 50e-12, Lam);   // spans 6500-14000 cm-1 and beyond
                    foreach (var (tag, ax) in new[] { ("main", main), ("tail", tail), ("wide", wide) })
                    {
                        var res = m.ComputeUncached(ax);
                        using (var bw = new BinaryWriter(File.Create(dump + "." + tag + ".bin"))) { foreach (var v in res.Dn) bw.Write(v); foreach (var v in res.AlphaPerM) bw.Write(v); }
                    }
                }
                var envAir = new JsonObject(); foreach (var kv in air) envAir.Set(kv.Key, kv.Value); envAir.Set("applyToGaps", true);
                var grid = O("tail", O("windowS", 2e-9), "snapCarrier", false);
                foreach (bool cached in new[] { false, true })
                {
                    HitranCache.MaxBytes = cached ? keep : 0; HitranCache.Clear();
                    string c = cached ? "cache on" : "cache off";
                    RunResult r = null;
                    Row("run, one 10 m gap, " + c, Time(() => r = Go(Cell(O("air", envAir), 1, 10.0, null), grid)), "main N = " + r.Output.Grid.N);
                    Row("same run again, " + c, Time(() => Go(Cell(O("air", envAir), 1, 10.0, null), grid)));
                    HitranCache.Clear();
                    Row("run, 20 x 0.5 m gaps, environment air, " + c, Time(() => Go(Cell(O("air", envAir), 20, 0.5, null), grid)));
                    HitranCache.Clear();
                    Row("run, 20 x 0.5 m gaps, each its own air, " + c, Time(() => Go(Cell(O("air", envAir), 20, 0.5, O("humidity", 0.45)), grid)));
                }
            }
            finally { HitranCache.MaxBytes = keep; HitranCache.Clear(); }
        }
    }
}
