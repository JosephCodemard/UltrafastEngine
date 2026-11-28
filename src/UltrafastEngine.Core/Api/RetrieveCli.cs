// Command-line front end of pulse retrieval: `ultrafast retrieve <method> <trace | spec.json> [options]` (the CLI's Program.cs calls Run).
// Lives in the core so the tests run exactly what the command does. Main class: RetrieveCli.
//   BuildRequest(args)  arguments -> the {"command": "retrieve", ...} request of Commands.Execute (paths made absolute)
//   Run(args, output)   builds the request, runs it, prints the summary lines; returns the exit code
// Modes: pcgpa / epie / dscan / gerchbergSaxton on one trace file (--kind, --fundamental, --reference for an XFROG gate, --material,
// --instrument, --iterations); multiFrog (alias doubleFrog) on a spec file {"traces": [{trace, kind, pulse, gate, reference}], "options"}
// whose relative paths are read from the spec's folder.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Api
{
    public static class RetrieveCli
    {
        public const string UsageLine = "usage: ultrafast retrieve <pcgpa|epie|dscan|gerchbergSaxton> <trace.npz|trace.json> [--kind ...] [--fundamental spectrum.csv] [--reference gate.csv] [-o dir]\n"
                                      + "       ultrafast retrieve multiFrog <spec.json> [--iterations n] [-o dir]";

        private static readonly HashSet<string> WithValue = new HashSet<string> { "--kind", "--fundamental", "--reference", "--material", "--instrument", "--iterations", "--wavelength-unit", "-o" };

        private static string Opt(string[] a, string name) { int i = Array.IndexOf(a, name); return i >= 0 && i + 1 < a.Length ? a[i + 1] : null; }

        private static List<string> Positional(string[] a)
        {
            var r = new List<string>();
            for (int i = 0; i < a.Length; i++) { if (a[i].StartsWith("-")) { if (WithValue.Contains(a[i])) i++; continue; } r.Add(a[i]); }
            return r;
        }

        /// <summary>The request for the command line <paramref name="args"/> (everything after "retrieve"); the second value is the base directory for relative paths.</summary>
        public static JsonObject BuildRequest(string[] a, out string baseDirectory)
        {
            baseDirectory = null;
            var p = Positional(a);
            if (p.Count < 2) throw new ArgumentException(UsageLine);
            string method = p[0];
            bool multi = string.Equals(method, "multiFrog", StringComparison.OrdinalIgnoreCase) || string.Equals(method, "doubleFrog", StringComparison.OrdinalIgnoreCase);
            JsonObject req;
            if (multi)
            {
                string spec = Path.GetFullPath(p[1]);
                req = JsonValue.ParseFile(spec).AsObject();
                baseDirectory = Path.GetDirectoryName(spec);
            }
            else
            {
                req = new JsonObject().Set("trace", Path.GetFullPath(p[1]));
                if (Opt(a, "--kind") != null) req.Set("kind", Opt(a, "--kind"));
                if (Opt(a, "--fundamental") != null) req.Set("fundamental", Path.GetFullPath(Opt(a, "--fundamental")));
                if (Opt(a, "--reference") != null) req.Set("reference", Path.GetFullPath(Opt(a, "--reference")));
                if (Opt(a, "--material") != null) req.Set("material", Opt(a, "--material"));
                if (Opt(a, "--instrument") != null) req.Set("instrument", Opt(a, "--instrument"));
                if (!req.Has("options")) req.Set("options", new JsonObject());
            }
            req.Set("command", "retrieve").Set("method", method);
            if (Opt(a, "--wavelength-unit") != null) req.Set("wavelengthUnit", Opt(a, "--wavelength-unit"));
            if (Opt(a, "--iterations") != null)
            {
                var opt = req.GetObject("options") ?? new JsonObject();
                opt.Set("maxIterations", int.Parse(Opt(a, "--iterations"), CultureInfo.InvariantCulture)); req.Set("options", opt);
            }
            req.Set("output", Path.GetFullPath(Opt(a, "-o") ?? "retrieval"));
            return req;
        }

        /// <summary>Runs the command; prints the result summary to <paramref name="output"/>. Returns 0, or 1 for a usage error.</summary>
        public static int Run(string[] args, TextWriter output, TextWriter error = null)
        {
            JsonObject req, res; string baseDir;
            try { req = BuildRequest(args, out baseDir); }
            catch (ArgumentException ex) when (ex.Message == UsageLine) { (error ?? output).WriteLine(UsageLine); return 1; }
            res = Commands.Execute(req, baseDir);
            string dir = req.GetString("output");
            if (res.GetString("method") == "multiFrog")
            {
                var errs = res.GetArray("traceErrors");
                var list = new List<string>(); if (errs != null) foreach (var e in errs) list.Add(e.AsDouble().ToString("G3", CultureInfo.InvariantCulture));
                output.WriteLine(string.Format(CultureInfo.InvariantCulture, "multiFrog: trace errors {0} after {1} iterations -> {2}", string.Join(", ", list), res.GetInt("iterations", 0), dir));
                var pulses = res.GetObject("pulses");
                if (pulses != null) foreach (var kv in pulses) output.WriteLine(string.Format(CultureInfo.InvariantCulture, "  pulse {0}: FWHM {1:G4} fs", kv.Key, kv.Value.AsObject().GetDouble("fwhmS", double.NaN) * 1e15));
            }
            else
                output.WriteLine(string.Format(CultureInfo.InvariantCulture, "{0}: error {1:G3} after {2} iterations, FWHM {3:G4} fs -> {4}", res.GetString("method"), res.GetDouble("error", double.NaN), res.GetInt("iterations", 0), res.GetDouble("fwhmS", double.NaN) * 1e15, dir));
            foreach (var n in res.GetArray("notes") ?? new JsonArray()) output.WriteLine("  " + n.AsString());
            return 0;
        }
    }
}
