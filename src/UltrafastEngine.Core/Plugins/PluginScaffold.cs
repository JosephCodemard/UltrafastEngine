// PluginScaffold.cs -- writes the starting folder of a new C# plugin (the CLI verb "ultrafast plugins new"): plugin.json, README,
// build files, a plugin class with one element, and a console program that checks it.
// PluginScaffold.Create(name, dir, engineDir, overwrite) returns the files written (paths relative to dir/name).
// PluginScaffold.TypeName / ClassName give the element type and class name derived from the plugin name.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;
using UltrafastEngine.Results;

namespace UltrafastEngine.Plugins
{
    /// <summary>Writes a plugin folder that builds, loads and passes its own checks, as a starting point for a new element.</summary>
    public static class PluginScaffold
    {
        /// <summary>The element type the scaffolded plugin registers: the plugin name in camel case ("my-attenuator" -> "myAttenuator").</summary>
        public static string TypeName(string name)
        {
            var c = ClassName(name);
            return char.ToLowerInvariant(c[0]) + c.Substring(1);
        }

        /// <summary>The C# name of the plugin: the plugin name in Pascal case ("my-attenuator" -> "MyAttenuator").</summary>
        public static string ClassName(string name)
            => string.Concat(name.Split(new[] { '-' }, StringSplitOptions.RemoveEmptyEntries).Select(p => char.ToUpperInvariant(p[0]) + p.Substring(1)));

        /// <summary>The folder of UltrafastEngine.Core.dll of the running engine (the reference the new project compiles against).</summary>
        public static string EngineFolder()
        {
            string dir = null;
            try { var loc = typeof(PluginScaffold).Assembly.Location; if (!string.IsNullOrEmpty(loc)) dir = Path.GetDirectoryName(loc); }
            catch (NotSupportedException) { }
            return dir ?? AppContext.BaseDirectory;
        }

        /// <summary>Writes the plugin folder <paramref name="dir"/>/<paramref name="name"/>.</summary>
        /// <param name="name">Plugin id: lower-case letters, digits and hyphens, starting with a letter.</param>
        /// <param name="dir">Folder to create the plugin folder in.</param>
        /// <param name="engineDir">Folder holding UltrafastEngine.Core.dll (null: the running engine's).</param>
        /// <param name="overwrite">Write into an existing folder, replacing the files of the scaffold (other files are kept).</param>
        /// <returns>The files written, relative to the plugin folder.</returns>
        public static IReadOnlyList<string> Create(string name, string dir, string engineDir = null, bool overwrite = false)
        {
            if (name == null || !Regex.IsMatch(name, "^[a-z][a-z0-9]*(-[a-z0-9]+)*$"))
                throw new ArgumentException("plugin name \"" + name + "\": use lower-case letters, digits and single hyphens, starting with a letter (for example my-attenuator).");
            if (PluginManager.FirstPartyIds.Contains(name))
                throw new ArgumentException("plugin name \"" + name + "\" is a plugin that ships with the engine; choose another name.");
            engineDir = Path.GetFullPath(engineDir ?? EngineFolder());
            if (!File.Exists(Path.Combine(engineDir, "UltrafastEngine.Core.dll")))
                throw new InvalidOperationException("no UltrafastEngine.Core.dll in " + engineDir + " (a single-file program has none on disk): run the command with a CLI that has the assembly next to it, "
                    + "or set UltrafastEngineDir in the project to the folder that holds it.");
            var root = Path.GetFullPath(Path.Combine(dir ?? ".", name));
            if (!overwrite && (File.Exists(root) || (Directory.Exists(root) && Directory.EnumerateFileSystemEntries(root).Any())))
                throw new InvalidOperationException(root + " exists and is not empty; choose another folder or pass --force to replace the scaffold's files.");

            string cls = ClassName(name), type = TypeName(name);
            var files = new List<(string Path, string Text)>
            {
                ("plugin.json", Manifest), ("README.md", Readme), ("Directory.Build.props", Isolate), ("Directory.Build.targets", Isolate),
                (".gitignore", GitIgnore), ("src/" + cls + ".csproj", Project), ("src/Plugin.cs", PluginSource),
                ("checks/" + cls + ".Checks.csproj", ChecksProject), ("checks/Program.cs", ChecksProgram),
            };
            var utf8 = new UTF8Encoding(false);
            foreach (var (path, text) in files)
            {
                var full = Path.Combine(root, path.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(full));
                // the engine folder last: a path may contain any of the other placeholders
                File.WriteAllText(full, text.Replace("\r\n", "\n").Replace("__NAME__", name).Replace("__CLASS__", cls).Replace("__TYPE__", type)
                    .Replace("__ENGINE_VERSION__", EngineInfo.Version).Replace("__ENGINE_DIR__", SecurityElement.Escape(engineDir)), utf8);
            }
            return files.Select(f => f.Path).ToArray();
        }

        private const string Manifest = @"{
  ""id"": ""__NAME__"",
  ""name"": ""__CLASS__"",
  ""version"": ""0.1.0"",
  ""description"": ""A flat attenuator element (__TYPE__)."",
  ""engine"": ""__ENGINE_VERSION__"",
  ""entry"": ""__CLASS__.Plugin"",
  // net48 (OpticStudio and other .NET Framework hosts) is built only when UltrafastEngineNet48Dir is set (README.md)
  ""assemblies"": { ""net10.0"": ""lib/net10.0/__CLASS__.dll"", ""net48"": ""lib/net48/__CLASS__.dll"" }
}
";

        private const string Readme = @"# __NAME__

An UltrafastEngine plugin with one element, `__TYPE__`: a flat power loss with the option `transmission` (power transmission, 0 to 1, default 0.5).

```bash
dotnet build src -c Release                  # builds out/__NAME__/ (plugin.json, README.md, lib/)
dotnet run --project checks -c Release       # loads out/__NAME__ and checks the element against its analytic answer
ultrafast plugins install out/__NAME__       # copies it into your plugin folder
```

Use it in a system file: `{ ""id"": ""loss"", ""type"": ""__TYPE__"", ""transmission"": 0.25 }`.

The project compiles against `UltrafastEngine.Core.dll` in the folder `UltrafastEngineDir` (set in the project file; override it with
`-p:UltrafastEngineDir=<folder>`). For a .NET Framework 4.8 build add `-p:UltrafastEngineNet48Dir=<folder of the net48 core assembly>`.
";

        private const string Isolate = @"<!-- Stops MSBuild from taking build settings from a folder above this one. -->
<Project>
</Project>
";

        private const string GitIgnore = @"bin/
obj/
out/
";

        private const string Project = @"<Project Sdk=""Microsoft.NET.Sdk"">
  <!-- The plugin. A build lays out ../out/__NAME__/ (plugin.json, README.md, lib/<framework>/). -->
  <PropertyGroup>
    <TargetFrameworks>net10.0</TargetFrameworks>
    <TargetFrameworks Condition=""'$(UltrafastEngineNet48Dir)' != ''"">net10.0;net48</TargetFrameworks>
    <AssemblyName>__CLASS__</AssemblyName>
    <RootNamespace>__CLASS__</RootNamespace>
    <LangVersion>latest</LangVersion>
    <!-- the folder that holds the engine's UltrafastEngine.Core.dll -->
    <UltrafastEngineDir Condition=""'$(UltrafastEngineDir)' == ''"">__ENGINE_DIR__</UltrafastEngineDir>
  </PropertyGroup>
  <ItemGroup>
    <!-- Private=false: the host supplies the core; the plugin folder must not hold a copy -->
    <Reference Include=""UltrafastEngine.Core"">
      <HintPath Condition=""'$(TargetFramework)' != 'net48'"">$(UltrafastEngineDir)/UltrafastEngine.Core.dll</HintPath>
      <HintPath Condition=""'$(TargetFramework)' == 'net48'"">$(UltrafastEngineNet48Dir)/UltrafastEngine.Core.dll</HintPath>
      <Private>false</Private>
    </Reference>
    <Reference Include=""System.Numerics"" Condition=""'$(TargetFramework)' == 'net48'"" />
  </ItemGroup>
  <Target Name=""LayoutPlugin"" AfterTargets=""Build"" Condition=""'$(TargetFramework)' != ''"">
    <Copy SourceFiles=""$(TargetPath)"" DestinationFolder=""$(MSBuildProjectDirectory)/../out/__NAME__/lib/$(TargetFramework)/"" />
    <Copy SourceFiles=""$(MSBuildProjectDirectory)/../plugin.json;$(MSBuildProjectDirectory)/../README.md"" DestinationFolder=""$(MSBuildProjectDirectory)/../out/__NAME__/"" />
  </Target>
</Project>
";

        private const string PluginSource = @"using UltrafastEngine.Physics;
using UltrafastEngine.Plugins;
using UltrafastEngine.Schema;

namespace __CLASS__
{
    public sealed class Plugin : IPlugin
    {
        public string Id => ""__NAME__"";                 // equals ""id"" in plugin.json
        public string Name => ""__CLASS__"";
        public string Version => ""0.1.0"";
        public string Description => ""A flat attenuator element (__TYPE__)."";

        public void Register(PluginContext ctx)
        {
            // a new element type: its compile function adds a linear term that runs after the element's own propagation
            ctx.RegisterElement(""__TYPE__"",
                (services, element, compiled) =>
                    compiled.Post.Add(new FilterTerm(new ConstantFilter(services.Num(element, ""transmission"", 0.5)), ""__TYPE__"")),
                // the declared options go into the schemas and the unknown-key checks
                new ComponentSpec(""element"", ""__TYPE__"", ""A flat power loss."")
                    .Num(""transmission"", """", ""Power transmission"", ""0.5""));
        }
    }
}
";

        private const string ChecksProject = @"<Project Sdk=""Microsoft.NET.Sdk"">
  <!-- A console program that loads ../out/__NAME__ and checks it. No test framework, no packages. -->
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <LangVersion>latest</LangVersion>
    <UltrafastEngineDir Condition=""'$(UltrafastEngineDir)' == ''"">__ENGINE_DIR__</UltrafastEngineDir>
  </PropertyGroup>
  <ItemGroup>
    <Reference Include=""UltrafastEngine.Core"">
      <HintPath>$(UltrafastEngineDir)/UltrafastEngine.Core.dll</HintPath>
    </Reference>
    <!-- builds the plugin first; the program loads it from out/ as the engine would, not as a reference -->
    <ProjectReference Include=""../src/__CLASS__.csproj"" ReferenceOutputAssembly=""false"" />
  </ItemGroup>
</Project>
";

        private const string ChecksProgram = @"using System;
using System.IO;
using UltrafastEngine.Plugins;

// Load the built plugin folder and compare the element with its analytic answer. Exit code 0: all checks passed.
var folder = args.Length > 0 ? args[0] : Find();
try
{
    var plugin = PluginHarness.Load(folder);
    Console.WriteLine($""loaded {plugin.Id} {plugin.Version}"");

    const string element = ""{ \""id\"": \""e\"", \""type\"": \""__TYPE__\"", \""transmission\"": 0.25 }"";
    PluginHarness.CheckKnownOptions(element);
    var result = PluginHarness.Run(element, energyJ: 1e-6);
    PluginHarness.CheckEnergyBalance(result);
    double outJ = result.Output.TotalEnergyJ();
    Console.WriteLine(FormattableString.Invariant($""output energy {outJ * 1e6:F6} uJ (expected 0.250000 uJ)""));
    if (Math.Abs(outJ - 0.25e-6) > 1e-15) throw new PluginCheckException(""the output energy is not transmission x input energy"");
    Console.WriteLine(""all checks passed"");
    return 0;
}
catch (PluginCheckException ex)
{
    Console.Error.WriteLine(""check failed: "" + ex.Message);
    return 1;
}

// the plugin folder the build laid out, searched upwards from this program
static string Find()
{
    for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
    {
        var f = Path.Combine(d.FullName, ""out"", ""__NAME__"");
        if (File.Exists(Path.Combine(f, ""plugin.json""))) return f;
    }
    return Path.Combine(""out"", ""__NAME__"");
}
";
    }
}
