// ZosExtension.cs -- the menu-integrated OpticStudio extension (WP Z6): what UltrafastEngine.Zemax.exe does when OpticStudio starts it
// from Programming > User Extensions (no arguments), and the installer that puts it into the folder OpticStudio lists.
//
// Main members
//   ZosExtension.Run(string[] args)      -- connect with ConnectToApplication, export the open system as the plan says, optionally run it
//   ZosExtension.Install(string[] args)  -- copy the program to <Documents>\Zemax\ZOS-API\Extensions\UltrafastEngine (never a ZOSAPI*.dll)
// The decisions (where the settings and export.json are, where the output goes, which files are copied) live in the OS-independent
// ExtensionPlan (UltrafastEngine.Zemax.Sampling) and are unit-tested; this file only connects and calls them.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UltrafastEngine.Engine;
using UltrafastEngine.Specs;

namespace UltrafastEngine.Zemax
{
    internal static class ZosExtension
    {
        /// <summary>OpticStudio started this program (Programming > User Extensions): export the open system. Exit codes as the other commands.</summary>
        public static int Run(string[] args)
        {
            string exeDir = AppDomain.CurrentDomain.BaseDirectory;
            Console.WriteLine("UltrafastEngine extension " + Assembly.GetExecutingAssembly().GetName().Version + " -- exports the system open in OpticStudio.");
            int code = RunCore(args, exeDir);
            if (code != 0) Console.WriteLine("(exit code " + code + ")");
            Pause(args);
            return code;
        }

        private static int RunCore(string[] args, string exeDir)
        {
            try
            {
                var list = args.ToList();
                if (!list.Contains("--extension") && !list.Contains("--interactive") && !list.Contains("--standalone")) list.Add("--extension");
                using (var conn = Connect(list.ToArray()))
                {
                    IOpticStudio os = new ZosOpticStudio(conn.System);
                    var plan = ExtensionPlan.Resolve(os.SystemFile, exeDir, File.Exists);
                    if (plan.Error != null) { Console.Error.WriteLine("error: " + plan.Error); return 1; }
                    Console.WriteLine("Export configuration: " + plan.ExportConfigPath + (plan.SettingsFile != null ? " (settings " + plan.SettingsFile + ")" : ""));
                    var cfg = ExportConfig.Load(plan.ExportConfigPath);
                    Directory.CreateDirectory(plan.OutputDir);
                    var (sys, sample) = Program.ExportFrom(os, cfg, Console.WriteLine);
                    if (plan.SamplePath != null) { sample.Save(plan.SamplePath); Console.WriteLine("Raw sample saved: " + plan.SamplePath); }
                    sys.Save(plan.SystemFilePath);
                    Console.WriteLine("Wrote " + plan.SystemFilePath);
                    if (plan.RunSpecPath != null)
                    {
                        var compiled = Compiler.Compile(sys, RunSpec.Load(plan.RunSpecPath));
                        foreach (var n in compiled.Notes) Console.WriteLine("  " + n);
                        foreach (var w in compiled.Warnings) Console.WriteLine("  WARNING: " + w);
                        var res = Executor.Execute(compiled, (id, i, n, f) => { });
                        string results = Path.Combine(plan.OutputDir, "results");
                        res.WriteAll(results);
                        Console.WriteLine("Results: " + results);
                    }
                    Console.WriteLine("Done. OpticStudio stays open with your system.");
                    return 0;
                }
            }
            catch (ZosConnectionException ex) { Console.Error.WriteLine("error: " + ex.Message); return ex.Failure == ZosConnectionFailure.InvalidArguments ? 1 : 4; }
            catch (Exception ex) { Console.Error.WriteLine("error: " + ex.Message); return 2; }
        }

        private static ZosConnection Connect(string[] a)
        {
            var options = ConnectionOptions.FromArgs(a);
            return ZosConnection.Connect(options, Console.WriteLine);
        }

        private static void Pause(string[] args)
        {
            if (args.Contains("--no-pause")) return;
            try { if (Console.IsInputRedirected) return; Console.WriteLine("Press any key to close this window."); Console.ReadKey(true); }
            catch { }
        }

        /// <summary>Copy the program next to the extension folder OpticStudio lists. Never copies a ZOSAPI*.dll; says what the user still has to do.</summary>
        public static int Install(string[] args)
        {
            int i = Array.IndexOf(args, "--target");
            string target = i >= 0 && i + 1 < args.Length ? args[i + 1] : ExtensionPlan.DefaultInstallFolder(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
            string src = AppDomain.CurrentDomain.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var files = ExtensionPlan.FilesToInstall(Directory.GetFiles(src, "*", SearchOption.AllDirectories));
            var skipped = Directory.GetFiles(src, "*", SearchOption.AllDirectories).Except(files).ToList();
            if (args.Contains("--dry-run"))
            {
                Console.WriteLine("Would copy " + files.Count + " files from " + src + " to " + target);
                return 0;
            }
            foreach (var f in files)
            {
                string dest = Path.Combine(target, f.Substring(src.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                File.Copy(f, dest, true);
            }
            Console.WriteLine("Copied " + files.Count + " files to " + target);
            Console.WriteLine("Next: copy ZOSAPI_NetHelper.dll from your OpticStudio installation (<install folder>\\ZOS-API\\Libraries) into that folder; this program never copies OpticStudio's files.");
            Console.WriteLine("Then restart OpticStudio: Programming > User Extensions lists \"UltrafastEngine\" (the program's file name).");
            foreach (var s in skipped) Console.WriteLine("  not copied (OpticStudio's own): " + Path.GetFileName(s));
            return 0;
        }
    }
}
