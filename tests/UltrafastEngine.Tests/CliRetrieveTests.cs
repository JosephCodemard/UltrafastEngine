// `ultrafast retrieve` from the command line: one test per mode (pcgpa, epie, dscan, XFROG with a measured reference file, multiFrog from a spec file).
// The tests call RetrieveCli.Run, the code the CLI executes, on files in a temporary folder; traces come from the engine's own instruments.
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using UltrafastEngine.Api;
using UltrafastEngine.Results;
using UltrafastEngine.Retrieval;
using UltrafastEngine.Serialization;
using UltrafastEngine.Systems;
using static UltrafastEngine.Tests.U;

namespace UltrafastEngine.Tests
{
    [TestArea("Retrieval from the command line")]
    public class CliRetrieveTests
    {
        private static RunResult Measure(double lam, double fwhm, double gddFs2, JsonObject instrument)
        {
            var o = O("format", "ultrafast-system", "version", 2, "name", "r");
            o.Set("elements", A(O("id", "x", "type", "probe")));
            var run = O("format", "ultrafast-run", "version", 2);
            run.Set("pulse", O("shape", "gaussian", "centerWavelengthM", lam, "durationFwhmS", fwhm, "energyJ", 1e-9, "chirp", O("gddFs2", gddFs2)));
            run.Set("instruments", A(instrument));
            return Simulation.Run(SystemDescription.FromJson(o), Specs.RunSpec.FromJson(run));
        }

        private static double[] Arr(RunResult r, string name, string suffix) => r.Instruments.Single(i => i.Name == name).Arrays.Single(a => a.Name == name + "_" + suffix).Data;

        private static string TraceFile(string dir, string file, RunResult r, string name, string rowKey = "delay_s", string colKey = "omega_rad_s")
        {
            var rows = Arr(r, name, rowKey); var cols = Arr(r, name, colKey);
            string f = Path.Combine(dir, file);
            NpzWriter.Write(f, new[] { new NdArray(rowKey, rows), new NdArray(colKey, cols), new NdArray("trace", Arr(r, name, "trace"), rows.Length, cols.Length) });
            return f;
        }

        private static string Temp() { string d = Path.Combine(Path.GetTempPath(), "uf-cli-retrieve-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(d); return d; }

        private static (int Code, string Text) Cli(params string[] args)
        {
            var sw = new StringWriter(CultureInfo.InvariantCulture);
            int code = RetrieveCli.Run(args, sw, sw);
            return (code, sw.ToString());
        }

        /// <summary>Spectral phase fit: GDD from the retrieved spectrum (weighted quadratic fit over the part above 5 % of the peak).</summary>
        private static double Gdd(double[] omega, double omega0, System.Numerics.Complex[] spectrum)
        {
            var I = spectrum.Select(z => z.Magnitude * z.Magnitude).ToArray(); double mx = I.Max();
            var ph = UltrafastEngine.Numerics.PhaseUnwrap.Unwrap(spectrum.Select(z => z.Phase).ToArray());
            double s0 = 0, s1 = 0, s2 = 0, s3 = 0, s4 = 0, t0 = 0, t1 = 0, t2 = 0;
            for (int i = 0; i < I.Length; i++)
            {
                if (I[i] < 0.05 * mx) continue;
                double w = I[i], x = omega[i] - omega0, y = ph[i];
                s0 += w; s1 += w * x; s2 += w * x * x; s3 += w * x * x * x; s4 += w * x * x * x * x; t0 += w * y; t1 += w * x * y; t2 += w * x * x * y;
            }
            double D(double a, double b, double c, double d, double e, double f, double g, double h, double k) => a * (e * k - f * h) - b * (d * k - f * g) + c * (d * h - e * g);
            return 2 * D(s0, s1, t0, s1, s2, t1, s2, s3, t2) / D(s0, s1, s2, s1, s2, s3, s2, s3, s4);
        }

        private static (double Fwhm, double Error) ReadResult(string dir)
        {
            var o = JsonValue.ParseFile(Path.Combine(dir, "retrieval.json")).AsObject();
            return (o.GetDouble("fwhmS", double.NaN), o.GetDouble("error", double.NaN));
        }

        [Test(Reference = "known chirped pulse (the FROG of the engine's own frog instrument)", Tolerance = "FROG error 5e-3, duration 3 %")]
        public void Cli_Pcgpa_And_Epie_RetrieveAnShgFrogFile()
        {
            string dir = Temp();
            try
            {
                var r = Measure(800e-9, 25e-15, 300, O("kind", "frog", "name", "frog", "points", 128));
                string trace = TraceFile(dir, "frog.npz", r, "frog");
                double trueFwhm = PulseMetrics.Summarize(r.Output).FwhmS;
                foreach (var m in new[] { "pcgpa", "epie" })
                {
                    string outDir = Path.Combine(dir, m);
                    var (code, text) = Cli(m, trace, "--kind", "shg-frog", "--iterations", m == "epie" ? "150" : "300", "-o", outDir);
                    Assert.Equal(0, code, m + " exit code");
                    Assert.True(text.StartsWith(m + ": error"), m + " prints its summary: " + text);
                    var (fwhm, err) = ReadResult(outDir);
                    Assert.Less(err, 5e-3, m + ": FROG error");
                    Assert.Close(trueFwhm, fwhm, 0.03, 0, m + ": duration");
                    Assert.True(File.Exists(Path.Combine(outDir, "retrieved_spectrum.csv")), m + ": spectrum CSV");
                }
            }
            finally { Directory.Delete(dir, true); }
        }

        [Test(Reference = "known spectral phase (GDD -40 fs^2, TOD 400 fs^3)", Tolerance = "residual 1 %, duration 5 %")]
        public void Cli_Dscan_RetrievesWithAFundamentalSpectrumFile()
        {
            string dir = Temp();
            try
            {
                var r = Measure(800e-9, 25e-15, -40, O("kind", "dscan", "name", "ds", "material", "FusedSilica", "insertionM", new[] { -3e-3, 3e-3 }, "steps", 41));
                string trace = TraceFile(dir, "dscan.npz", r, "ds", "insertion_m", "shg_wavelength_m");
                var w = r.Input.Grid.OmegaAbsolute; var s = r.Input.SpectralIntensity();
                string csv = Path.Combine(dir, "fundamental.csv");
                var lines = Enumerable.Range(0, w.Length).Where(i => w[i] > 0).OrderBy(i => -w[i])
                    .Select(i => string.Format(CultureInfo.InvariantCulture, "{0:R},{1:R}", 2 * Math.PI * 299792458.0 / w[i] * 1e9, s[i] * Math.Pow(2 * Math.PI * 299792458.0 / w[i], 2)));
                File.WriteAllLines(csv, new[] { "wavelength_nm,intensity" }.Concat(lines));
                string outDir = Path.Combine(dir, "d");
                var (code, text) = Cli("dscan", trace, "--fundamental", csv, "--material", "FusedSilica", "-o", outDir);
                Assert.Equal(0, code, "exit code");
                var (fwhm, err) = ReadResult(outDir);
                Assert.Less(err, 0.01, "d-scan residual: " + text);
                Assert.Close(PulseMetrics.Summarize(r.Output).FwhmS, fwhm, 0.05, 0, "duration");
            }
            finally { Directory.Delete(dir, true); }
        }

        /// <summary>The measured reference is a CSV of wavelength, intensity and spectral phase of a chirped Gaussian (written from its analytic spectrum:
        /// I(W) = exp(-W^2 T0^2), phase GDD W^2 / 2). The XFROG trace comes from the engine with the same reference pulse. The known gate fixes
        /// the time direction, so the sign of the chirp must come out right.</summary>
        [Test(Reference = "known chirped pulse, reference given as a spectrum file", Tolerance = "FROG error 1e-2, duration 3 %, GDD 8 % with its sign")]
        public void Cli_Xfrog_UsesAMeasuredReferenceFile()
        {
            string dir = Temp();
            try
            {
                double lamR = 1200e-9, fwR = 20e-15, gddR = 150, c = 299792458.0;
                var reference = O("shape", "gaussian", "centerWavelengthM", lamR, "durationFwhmS", fwR, "chirp", O("gddFs2", gddR));
                double t0 = fwR / (2 * Math.Sqrt(Math.Log(2))), w0 = 2 * Math.PI * c / lamR;
                string csv = Path.Combine(dir, "reference.csv");
                var rows = Enumerable.Range(0, 2400).Select(i =>
                {
                    double lam = (800 + i * 0.5) * 1e-9, W = 2 * Math.PI * c / lam - w0;
                    return string.Format(CultureInfo.InvariantCulture, "{0:R},{1:R},{2:R}", lam * 1e9, Math.Exp(-W * W * t0 * t0) / (lam * lam), 0.5 * gddR * 1e-30 * W * W);
                });
                File.WriteAllLines(csv, new[] { "# measured reference gate", "wavelength_nm,intensity,phase_rad" }.Concat(rows));
                foreach (double gdd in new[] { 300.0, -300.0 })
                {
                    var r = Measure(800e-9, 25e-15, gdd, O("kind", "xfrog", "name", "x", "points", 128, "reference", reference));
                    string trace = TraceFile(dir, "xfrog.npz", r, "x");
                    string outDir = Path.Combine(dir, "x" + gdd.ToString(CultureInfo.InvariantCulture));
                    var (code, text) = Cli("pcgpa", trace, "--kind", "xfrog", "--reference", csv, "--iterations", "300", "-o", outDir);
                    Assert.Equal(0, code, "exit code");
                    var (fwhm, err) = ReadResult(outDir);
                    Assert.Less(err, 1e-2, "gdd " + gdd + ": XFROG error: " + text);
                    Assert.Close(PulseMetrics.Summarize(r.Output).FwhmS, fwhm, 0.03, 0, "gdd " + gdd + ": duration");
                    var npz = NpzWriter.Read(Path.Combine(outDir, "retrieval.npz")).ToDictionary(a => a.Name, a => a.Data);
                    var spec = npz["spectrum_re"].Select((v, i) => new System.Numerics.Complex(v, npz["spectrum_im"][i])).ToArray();
                    double w0s = 0, sw = 0; for (int i = 0; i < spec.Length; i++) { double v = spec[i].Magnitude * spec[i].Magnitude; w0s += v * npz["omega_rad_s"][i]; sw += v; }
                    Assert.Close(gdd, Gdd(npz["omega_rad_s"], w0s / sw, spec) * 1e30, 0.08, 0, "gdd " + gdd + ": GDD with its sign");
                }
                // a trace without a reference is refused with the way out
                var r0 = Measure(800e-9, 25e-15, 300, O("kind", "xfrog", "name", "x", "points", 64, "reference", reference));
                var f0 = TraceFile(dir, "noref.npz", r0, "x");
                string msg = null;
                try { Cli("pcgpa", f0, "--kind", "xfrog", "-o", Path.Combine(dir, "none")); } catch (Exception ex) { msg = ex.Message; }
                Assert.True(msg != null && msg.Contains("reference"), "a missing reference is an error that names it: " + msg);
            }
            finally { Directory.Delete(dir, true); }
        }

        /// <summary>Double FROG from a spec file with paths relative to it: both pulses come out with the sign of their chirp (SHG-FROG alone cannot tell).</summary>
        [Test(Reference = "Kida et al. 2014 double FROG; known GDD +195 and +580 fs^2", Tolerance = "trace errors 1.5e-2, GDD 6 % with sign")]
        public void Cli_MultiFrog_RetrievesTwoPulsesFromASpecFile()
        {
            string dir = Temp();
            try
            {
                var refPulse = O("shape", "gaussian", "centerWavelengthM", 800e-9, "durationFwhmS", 30e-15, "chirp", O("gddFs2", 195));
                var rr = Measure(800e-9, 30e-15, 195, O("kind", "frog", "type", "shg", "name", "fr", "points", 128));
                var rt = Measure(1200e-9, 40e-15, 580, O("kind", "frog", "type", "shg", "name", "ft", "points", 128));
                var rx = Measure(1200e-9, 40e-15, 580, O("kind", "xfrog", "name", "fx", "points", 128, "reference", refPulse));
                TraceFile(dir, "ref.npz", rr, "fr"); TraceFile(dir, "test.npz", rt, "ft"); TraceFile(dir, "cross.npz", rx, "fx");
                var spec = O("traces", A(O("trace", "ref.npz", "kind", "shg-frog", "pulse", "ref"), O("trace", "test.npz", "kind", "shg-frog", "pulse", "test"),
                                         O("trace", "cross.npz", "kind", "xfrog", "pulse", "test", "gate", "ref")), "options", O("maxIterations", 600, "seed", 1));
                File.WriteAllText(Path.Combine(dir, "multi.json"), spec.ToJson(true));
                string outDir = Path.Combine(dir, "out");
                var (code, text) = Cli("multiFrog", Path.Combine(dir, "multi.json"), "-o", outDir);
                Assert.Equal(0, code, "exit code");
                Assert.True(text.Contains("pulse ref") && text.Contains("pulse test"), "both pulses are reported: " + text);
                var o = JsonValue.ParseFile(Path.Combine(outDir, "retrieval.json")).AsObject();
                Assert.Less(o.GetArray("traceErrors").Max(x => x.AsDouble()), 1.5e-2, "trace errors");
                Assert.Close(PulseMetrics.Summarize(rr.Output).FwhmS, o.GetObject("pulses").GetObject("ref").GetDouble("fwhmS", double.NaN), 0.05, 0, "reference duration");
                Assert.Close(PulseMetrics.Summarize(rt.Output).FwhmS, o.GetObject("pulses").GetObject("test").GetDouble("fwhmS", double.NaN), 0.05, 0, "test duration");
                Assert.True(File.Exists(Path.Combine(outDir, "retrieved_spectrum_ref.csv")) && File.Exists(Path.Combine(outDir, "retrieved_spectrum_test.csv")), "one spectrum CSV per pulse");
                // the chirp sign of the test pulse, from its spectrum CSV: retrieved GDD must be positive (+580)
                Assert.Close(580, CsvGdd(Path.Combine(outDir, "retrieved_spectrum_test.csv")), 0.06, 0, "test GDD with its sign");
                Assert.Close(195, CsvGdd(Path.Combine(outDir, "retrieved_spectrum_ref.csv")), 0.06, 0, "reference GDD with its sign");
                // usage error
                Assert.Equal(1, Cli("multiFrog").Code, "missing spec is a usage error");
            }
            finally { Directory.Delete(dir, true); }
        }

        /// <summary>GDD (fs^2) from a retrieved_spectrum.csv (wavelength nm, intensity, phase rad): weighted quadratic fit in the frequency offset.</summary>
        private static double CsvGdd(string csv)
        {
            UltrafastEngine.Pulses.PulseSpec.LoadCsv(csv, out var wl, out var inten, out var phase);
            int n = wl.Length; var w = new double[n]; var I = new double[n];
            for (int i = 0; i < n; i++) { w[i] = 2 * Math.PI * 299792458.0 / wl[i]; I[i] = inten[i]; }
            var idx = Enumerable.Range(0, n).OrderBy(i => w[i]).ToArray();
            var ws = idx.Select(i => w[i]).ToArray(); var Is = idx.Select(i => I[i]).ToArray(); var ph = UltrafastEngine.Numerics.PhaseUnwrap.Unwrap(idx.Select(i => phase[i]).ToArray());
            double mx = Is.Max(), sw = 0, sx = 0; for (int i = 0; i < n; i++) { sw += Is[i]; sx += Is[i] * ws[i]; }
            double w0 = sx / sw, s0 = 0, s1 = 0, s2 = 0, s3 = 0, s4 = 0, t0 = 0, t1 = 0, t2 = 0;
            for (int i = 0; i < n; i++)
            {
                if (Is[i] < 0.05 * mx) continue;
                double q = Is[i], x = ws[i] - w0, y = ph[i];
                s0 += q; s1 += q * x; s2 += q * x * x; s3 += q * x * x * x; s4 += q * x * x * x * x; t0 += q * y; t1 += q * x * y; t2 += q * x * x * y;
            }
            double D(double a, double b, double c, double d, double e, double f, double g, double h, double k) => a * (e * k - f * h) - b * (d * k - f * g) + c * (d * h - e * g);
            return 2 * D(s0, s1, t0, s1, s2, t1, s2, s3, t2) / D(s0, s1, s2, s1, s2, s3, s2, s3, s4) * 1e30;
        }
    }
}
