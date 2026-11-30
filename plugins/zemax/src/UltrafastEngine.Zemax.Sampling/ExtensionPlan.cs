// ExtensionPlan.cs -- the OS-independent half of the menu-integrated OpticStudio extension (WP Z6): where the extension finds its
// settings and its export configuration, where it writes, and which files an installation copies. The Windows program
// (UltrafastEngine.Zemax, ZosExtension.cs) connects with ConnectToApplication, then does what this plan says.
//
// Main types
//   ExtensionSettings   ExtensionSettings.FromJson(JsonObject) / Load(path)   -- the optional UltrafastEngine.Zemax.extension.json
//   ExtensionPlan       ExtensionPlan.Resolve(lensFile, exeDir, exists, load)  -- settings, export config, outputs (or the reason there are none)
//                       ExtensionPlan.FilesToInstall(IEnumerable<string>)      -- the files to copy: never a ZOSAPI*.dll
//                       ExtensionPlan.DefaultInstallFolder(string documents)   -- <Documents>\Zemax\ZOS-API\Extensions\UltrafastEngine
//
// OpticStudio lists the programs in <Documents>\Zemax\ZOS-API\Extensions under Programming > User Extensions (the menu entry is the
// program's file name) and starts the chosen one WITHOUT arguments: the extension therefore takes everything from files, beside the
// lens file first (a project keeps its export there), then beside the program.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Zemax
{
    /// <summary>
    /// <c>UltrafastEngine.Zemax.extension.json</c>:
    /// <code>{ "exportConfig": "export.json", "runSpec": "run.json", "outputDir": "UltrafastEngine", "saveSample": true, "pause": true }</code>
    /// Relative paths are relative to the settings file. All keys are optional.
    /// </summary>
    public sealed class ExtensionSettings
    {
        public string ExportConfig, RunSpec, OutputDir;
        /// <summary>Also write the raw sample (<c>.ufsample.json</c>) next to the system file (default true).</summary>
        public bool SaveSample = true;
        /// <summary>Wait for a key at the end so the console window stays readable (default true).</summary>
        public bool Pause = true;
        /// <summary>Folder of the settings file (null: no settings file).</summary>
        public string Folder;

        public static ExtensionSettings FromJson(JsonObject o, string folder = null) => new ExtensionSettings
        {
            ExportConfig = o.GetString("exportConfig"), RunSpec = o.GetString("runSpec"), OutputDir = o.GetString("outputDir"),
            SaveSample = o.GetBool("saveSample", true), Pause = o.GetBool("pause", true), Folder = folder
        };

        public static ExtensionSettings Load(string path) => FromJson(JsonValue.ParseFile(path).AsObject(), Path.GetDirectoryName(Path.GetFullPath(path)));
    }

    /// <summary>What an extension run does, resolved from the lens file and the files around it.</summary>
    public sealed class ExtensionPlanResult
    {
        public string SettingsFile, ExportConfigPath, RunSpecPath, OutputDir, SystemFilePath, SamplePath;
        public ExtensionSettings Settings;
        /// <summary>Why nothing can run (null when it can): says what is missing and where it looked.</summary>
        public string Error;
        /// <summary>The places searched for the export configuration.</summary>
        public List<string> Searched { get; } = new List<string>();
    }

    public static class ExtensionPlan
    {
        public const string SettingsName = "UltrafastEngine.Zemax.extension.json";

        public static ExtensionPlanResult Resolve(string lensFile, string exeDir, Func<string, bool> exists, Func<string, ExtensionSettings> load = null)
        {
            exists = exists ?? File.Exists; load = load ?? ExtensionSettings.Load;
            var r = new ExtensionPlanResult();
            if (string.IsNullOrWhiteSpace(lensFile))
            {
                r.Error = "The lens in OpticStudio has no file name. Save it first (File > Save As): the export is written next to it, and its export.json is looked up there.";
                return r;
            }
            string lensDir = Path.GetDirectoryName(Path.GetFullPath(lensFile)), lensName = Path.GetFileNameWithoutExtension(lensFile);
            foreach (var cand in new[] { Path.Combine(lensDir, SettingsName), Path.Combine(exeDir ?? "", SettingsName) })
                if (exeDir != null || cand.StartsWith(lensDir, StringComparison.Ordinal))
                    if (exists(cand)) { r.SettingsFile = cand; break; }
            var s = r.SettingsFile != null ? load(r.SettingsFile) : new ExtensionSettings();
            r.Settings = s;
            string baseDir = s.Folder ?? lensDir;
            string Rel(string p, string dir) => Path.IsPathRooted(p) ? p : Path.GetFullPath(Path.Combine(dir, p));

            if (s.ExportConfig != null) { r.ExportConfigPath = Rel(s.ExportConfig, baseDir); r.Searched.Add(r.ExportConfigPath); if (!exists(r.ExportConfigPath)) r.ExportConfigPath = null; }
            else
                foreach (var cand in new[] { Path.Combine(lensDir, lensName + ".export.json"), Path.Combine(lensDir, "export.json"), exeDir == null ? null : Path.Combine(exeDir, "export.json") })
                {
                    if (cand == null) continue;
                    r.Searched.Add(cand);
                    if (exists(cand)) { r.ExportConfigPath = cand; break; }
                }
            if (r.ExportConfigPath == null)
            {
                r.Error = "No export configuration found. Looked for: " + string.Join(", ", r.Searched) +
                    ". Put an export.json (copy of the program's examples\\export.json, edited for your system) next to the lens file, or name it with \"exportConfig\" in " + SettingsName + ".";
                return r;
            }
            if (s.RunSpec != null)
            {
                r.RunSpecPath = Rel(s.RunSpec, baseDir);
                if (!exists(r.RunSpecPath)) { r.Error = "The run spec '" + r.RunSpecPath + "' named by \"runSpec\" does not exist."; return r; }
            }
            r.OutputDir = s.OutputDir != null ? Rel(s.OutputDir, baseDir) : Path.Combine(lensDir, "UltrafastEngine");
            r.SystemFilePath = Path.Combine(r.OutputDir, lensName + ".ufs");
            r.SamplePath = s.SaveSample ? Path.Combine(r.OutputDir, lensName + ".ufsample.json") : null;
            return r;
        }

        /// <summary>The files an installation copies: everything except OpticStudio's own ZOS-API assemblies (Ansys property: never copied by us;
        /// the user copies <c>ZOSAPI_NetHelper.dll</c> from their installation themselves).</summary>
        public static List<string> FilesToInstall(IEnumerable<string> files) =>
            files.Where(f => !Path.GetFileName(f).StartsWith("ZOSAPI", StringComparison.OrdinalIgnoreCase)).ToList();

        public static string DefaultInstallFolder(string documents) => Path.Combine(documents, "Zemax", "ZOS-API", "Extensions", "UltrafastEngine");
    }
}
