using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UltrafastEngine.Plugins.Fitting;
using UltrafastEngine.Plugins.Gpu;
using UltrafastEngine.Results;
using UltrafastEngine.Serialization;
using UltrafastEngine.Specs;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    /// <summary>Faster fits (WP MD1a): the conditions of one evaluation and the points of a population or a Jacobian run as one batch
    /// (<c>fit.batch</c>), and a content-keyed warm-start cache (<c>fit.warmStart</c>) answers repeated evaluations. Both must leave the
    /// result unchanged: bit for bit on the CPU, to 1e-9 on a device (PoCL here). docs/plugins/fitting.md#faster-fits-batching-and-the-warm-start-cache.</summary>
    [TestArea("Fitting plugin: batching and warm-start cache")]
    public class FittingBatchTests
    {
        private const double Lam = 1030e-9;
        private static readonly JsonObject Grid = O("auto", false, "n", 4096, "windowS", 20e-12);
        private static string R(double v) => v.ToString("R", CultureInfo.InvariantCulture);
        private static long Bits(double v) => BitConverter.DoubleToInt64Bits(v);

        private static JsonObject Filter(JsonValue fwhm, JsonValue centre)
        {
            var o = O("id", "filter", "type", "transform");
            o.Set("operators", new JsonArray(new[] { O("kind", "spectralAmplitude", "shape", "gaussian", "fwhmNm", fwhm, "centerWavelengthNm", centre) }));
            return o;
        }

        private static void WriteSpectrum(string dir, RunResult r, string file, double noise, int seed)
        {
            var ins = r.Instruments.First(i => i.Name == "spec");
            var x = ins.Arrays.First(a => a.Name.EndsWith("_wavelength_m")).Data; var y = ins.Arrays.First(a => a.Name.EndsWith("_spectrum")).Data;
            double max = y.Max(); var rnd = new Random(seed);
            using (var w = new StreamWriter(Path.Combine(dir, file)))
            {
                w.WriteLine("wavelength_nm,intensity");
                for (int i = 0; i < x.Length; i += 4)
                {
                    double g = Math.Sqrt(-2 * Math.Log(1 - rnd.NextDouble())) * Math.Cos(2 * Math.PI * rnd.NextDouble());
                    w.WriteLine(R(x[i] * 1e9) + "," + R(y[i] + noise * max * g));
                }
            }
        }

        private static string NewDir() { var d = Path.Combine(Path.GetTempPath(), "uf-batch-" + Guid.NewGuid().ToString("N").Substring(0, 8)); Directory.CreateDirectory(d); return d; }

        /// <summary>A two-condition spectral-filter fit; <paramref name="tag"/> makes the data (hence the cache keys) unique to a test.</summary>
        private static (SystemDescription, string, Func<JsonObject, RunSpec>) Case(int tag)
        {
            var dir = NewDir();
            var spec = O("kind", "spectrometer", "name", "spec", "resolutionM", 0.2e-9);
            var truth = Sys(Filter(8.0 + 0.001 * tag, 1034.0));
            foreach (var (file, fs, seed) in new[] { ("a.csv", 100e-15, 3), ("b.csv", 40e-15, 4) })
                WriteSpectrum(dir, Go(truth, Spec(Gauss(Lam, fs, 1e-6), O("grid", Grid, "instruments", A(spec)))), file, 0.02, seed);
            var sys = Sys(Filter(O("value", 12.0, "fit", true, "min", 2.0, "max", 30.0), O("value", 1030.0, "fit", true, "min", 1020.0, "max", 1040.0)));
            var meas = O("kind", "spectrometer", "name", "spec", "resolutionM", 0.2e-9); meas.Set("measured", O("file", "a.csv", "sigma", 0.02));
            JsonObject Cnd(string nm, string file, double fs) => O("name", nm, "set", O("pulse/durationFwhmS", fs, "instrument:spec/measured/file", file));
            return (sys, dir, fit =>
            {
                fit.Set("freezeGrid", false).Set("conditions", A(Cnd("long", "a.csv", 100e-15), Cnd("short", "b.csv", 40e-15)));
                return RunSpec.FromJson(O("format", "ultrafast-run", "pulse", Gauss(Lam, 100e-15, 1e-6), "grid", Grid, "fit", fit, "instruments", A(meas)), dir);
            });
        }

        private static void SameBits(Plugins.Fitting.FitReport a, Plugins.Fitting.FitReport b, string label)
        {
            Assert.Equal(a.Parameters.Count, b.Parameters.Count, label + ": parameter count");
            for (int i = 0; i < a.Parameters.Count; i++) Assert.True(Bits(a.Parameters[i].Value) == Bits(b.Parameters[i].Value), label + ": " + a.Parameters[i].Name + " " + R(a.Parameters[i].Value) + " vs " + R(b.Parameters[i].Value));
            Assert.True(Bits(a.Chi2Final) == Bits(b.Chi2Final), label + ": chi^2 " + R(a.Chi2Final) + " vs " + R(b.Chi2Final));
            Assert.Equal(a.Iterations, b.Iterations, label + ": iterations");
        }

        [Test(Category = "fitting", Reference = "batched evaluation equals sequential", Tolerance = "bit for bit on the CPU")]
        public void Batch_LevenbergMarquardt_EqualsSequentialBitForBit()
        {
            var (sys, _, mk) = Case(1);
            var seq = Go(sys, mk(O("batch", "off", "warmStart", false))).Fit();
            var bat = Go(sys, mk(O("batch", "on", "warmStart", false, "parallel", 3))).Fit();
            SameBits(seq, bat, "LM");
            Assert.Equal(seq.Evaluations, bat.Evaluations, "same number of simulations");
        }

        [Test(Category = "fitting", Reference = "batched population equals sequential", Tolerance = "bit for bit on the CPU")]
        public void Batch_CmaEsPopulation_EqualsSequentialBitForBit()
        {
            var (sys, _, mk) = Case(2);
            JsonObject F(string batch, int parallel) => O("estimator", "cmaes", "maxIterations", 4, "population", 6, "polish", false, "seed", 7, "batch", batch, "warmStart", false, "parallel", parallel);
            var seq = Go(sys, mk(F("off", 1))).Fit();
            var bat = Go(sys, mk(F("on", 4))).Fit();
            SameBits(seq, bat, "CMA-ES");
        }

        [Test(Category = "fitting", Reference = "warm start equals cold", Tolerance = "bit for bit")]
        public void WarmStart_SecondFit_ReadsTheCacheAndEqualsTheColdFit()
        {
            var (sys, _, mk) = Case(3);
            var cold = Go(sys, mk(O("warmStart", false)));
            var first = Go(sys, mk(O("warmStart", true)));          // fills the cache
            var warm = Go(sys, mk(O("warmStart", true)));           // identical content: served from it
            SameBits(cold.Fit(), first.Fit(), "first fit with the cache on");
            SameBits(cold.Fit(), warm.Fit(), "warm fit");
            var note = warm.Notes.FirstOrDefault(n => n.StartsWith("fit warm start"));
            Assert.True(note != null, "the warm fit reports its cache hits: " + string.Join(" | ", warm.Notes));
            Assert.True(!cold.Notes.Any(n => n.StartsWith("fit warm start")), "no hits with the cache off");
        }

        [Test(Category = "fitting", Reference = "warm start equals cold", Tolerance = "bit for bit")]
        public void WarmStart_ChangedData_IsNotServedFromTheCache()
        {
            var (sys, dir, mk) = Case(4);
            var a = Go(sys, mk(O())).Fit();
            // same file names, other content: the key hashes the file bytes, so nothing may come from the cache
            // A uniform factor is not enough: the measured spectrum is compared after normalisation, so x1.05 can leave chi^2 equal up to
            // rounding (the last bit then depends on the platform: it failed on Windows). A tilt across the band changes the shape.
            var all = File.ReadAllLines(Path.Combine(dir, "a.csv"));
            var lines = all.Select((l, i) => i == 0 ? l : l.Split(',')[0] + "," + R(double.Parse(l.Split(',')[1], CultureInfo.InvariantCulture) * (1 + 0.5 * i / all.Length))).ToArray();
            File.WriteAllLines(Path.Combine(dir, "a.csv"), lines);
            var b = Go(sys, mk(O()));
            var cold = Go(sys, mk(O("warmStart", false)));
            SameBits(cold.Fit(), b.Fit(), "changed data");
            Assert.True(Math.Abs(a.Chi2Final - b.Fit().Chi2Final) > 1e-6 * Math.Abs(a.Chi2Final), "the changed data change chi^2 (so a stale hit would show)");
        }

        [Test(Category = "fitting")]
        public void WarmStart_Cache_IsBoundedAndLeastRecentlyUsed()
        {
            var c = new WarmStartCache(10 * (8 * 4 + 64));
            for (int i = 0; i < 10; i++) c.Put("k" + i, new double[] { i, i, i, i });
            Assert.Equal(10, c.Count, "ten entries fit");
            Assert.True(c.TryGet("k0", out var d0) && d0[0] == 0, "k0 is there (and now the most recently used)");
            c.Put("k10", new double[] { 10, 10, 10, 10 });
            Assert.Equal(10, c.Count, "bounded");
            Assert.True(!c.TryGet("k1", out _), "the least recently used entry (k1) left");
            Assert.True(c.TryGet("k0", out _), "k0 stayed");
            d0[0] = 99; c.TryGet("k0", out var again);
            Assert.True(again[0] == 0, "the cache hands out copies");
            c.Configure(0); Assert.Equal(0, c.Count, "a zero bound empties it");
        }

        [Test(Category = "fitting")]
        public void WarmStart_Key_DependsOnContentAndDataFiles()
        {
            var dir = NewDir(); File.WriteAllText(Path.Combine(dir, "d.csv"), "1,2\n");
            var s = O("elements", A()); var r = O("pulse", O("energyJ", 1e-6, "file", "d.csv"));
            string k0 = WarmStartCache.Key(s, r, 1, dir);
            Assert.True(k0 == WarmStartCache.Key((JsonObject)JsonValue.Parse(s.ToJson(false)), (JsonObject)JsonValue.Parse(r.ToJson(false)), 1, dir), "equal content, equal key");
            Assert.True(k0 != WarmStartCache.Key(s, r, 2, dir), "weight");
            File.WriteAllText(Path.Combine(dir, "d.csv"), "1,3\n");
            Assert.True(k0 != WarmStartCache.Key(s, r, 1, dir), "file content");
            r.GetObject("pulse").Set("energyJ", 2e-6);
            Assert.True(k0 != WarmStartCache.Key(s, r, 1, dir), "document content");
        }

        [Test(Category = "fitting")]
        public void WarmStart_Key_ChangesWhenAFileIsRewrittenWithTheSameLengthAndTime()
        {
            var dir = NewDir(); var path = Path.Combine(dir, "d.csv");
            var s = O("elements", A()); var r = O("pulse", O("energyJ", 1e-6, "file", "d.csv"));
            File.WriteAllText(path, "1,2\n");
            var stamp = File.GetLastWriteTimeUtc(path);
            string k0 = WarmStartCache.Key(s, r, 1, dir);
            for (int i = 0; i < 20; i++)
            {
                File.WriteAllText(path, i % 2 == 0 ? "1,3\n" : "1,2\n");
                File.SetLastWriteTimeUtc(path, stamp);   // the worst case of a coarse clock: same length, same time
                string k = WarmStartCache.Key(s, r, 1, dir);
                Assert.True((k == k0) == (i % 2 == 1), "same length and time, different bytes: the key follows the content (round " + i + ")");
            }
        }

        // ------------------------------------------------------------------------------------------ device (PoCL / CUDA)

        [Test(Category = "gpu", Reference = "device batch equals sequential on the same device", Tolerance = "1e-9 relative")]
        public void Batch_OnADevice_ConditionsShareLaunches_AndEqualSequential()
        {
            GpuBackend dev = null;
            foreach (GpuBackend b in new GpuBackend[] { GpuPlugin.Cuda, GpuPlugin.OpenCl })
                if (dev == null && b.Unavailable == null && b.Devices.Any(d => d.Usable)) dev = b;
            if (dev == null) { Assert.Skip("no CUDA or OpenCL device with double precision (" + GpuPlugin.OpenCl.Unavailable + ")"); return; }
            var dir = NewDir();
            var compute = O("backend", dev.Name, "gpuMinPoints", 1);
            var (sj, rj) = GpuSelfTest.ProblemJson("vector", 2048, 0, compute);
            var energies = new[] { 1e-6, 2e-6, 3e-6 };
            var spec = O("kind", "spectrometer", "name", "spec", "resolutionM", 0.5e-9);
            for (int k = 0; k < energies.Length; k++)
            {
                var t = (JsonObject)JsonValue.Parse(rj.ToJson(false)); t.GetObject("pulse").Set("energyJ", energies[k]); t.Set("instruments", A(spec));
                WriteSpectrum(dir, Go(SystemDescription.FromJson((JsonObject)JsonValue.Parse(sj.ToJson(false))), RunSpec.FromJson(t)), "e" + k + ".csv", 0.0, 1);
            }
            RunResult Fit(string batch)
            {
                var r = (JsonObject)JsonValue.Parse(rj.ToJson(false));
                var meas = O("kind", "spectrometer", "name", "spec", "resolutionM", 0.5e-9); meas.Set("measured", O("file", "e0.csv", "sigma", 0.02));
                r.Set("instruments", A(meas));
                r.Set("fit", O("freezeGrid", false, "maxIterations", 3, "batch", batch, "warmStart", false,
                    "parameters", A(O("path", "element:plate/lengthM", "name", "L", "initial", 4e-3, "min", 1e-3, "max", 1e-2)),
                    "conditions", A(energies.Select((e, k) => (JsonValue)O("name", "e" + k, "set", O("pulse/energyJ", e, "instrument:spec/measured/file", "e" + k + ".csv"))).ToArray())));
                return Go(SystemDescription.FromJson((JsonObject)JsonValue.Parse(sj.ToJson(false))), RunSpec.FromJson(r, dir));
            }
            var seq = Fit("off"); var bat = Fit("auto");
            double Lseq = seq.Fit().Parameters[0].Value, Lbat = bat.Fit().Parameters[0].Value;
            Assert.Close(Lseq, Lbat, 1e-9, 0, "fitted length: batched against sequential");
            Assert.Close(seq.Fit().Chi2Final, bat.Fit().Chi2Final, 1e-9, 1e-12, "chi^2: batched against sequential");
            var note = bat.Notes.FirstOrDefault(n => n.StartsWith("fit batching"));
            Assert.True(note != null && note.Contains("largest 3 members"), "the three conditions shared a launch: " + string.Join(" | ", bat.Notes));
            Assert.True(!seq.Notes.Any(n => n.StartsWith("fit batching")), "batch off: no ensembles");
        }
    }
}
