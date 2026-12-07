// Command-line front end of the JSON commands: `ultrafast command <name> [request.json | -] [-o out.json]` and `ultrafast command --list`
// (the CLI's Program.cs calls Run). The same dispatcher as the C API (`uf_command`) and Python (`ultrafast.command`): Commands.Execute, which also
// reaches the commands that plugins register (`coatings.response`, `hitran.fid`, ...). Lives in the core so the tests run exactly what the command does.
// Main class: CommandCli.
//   Run(args, input, output, error)   reads the request (a file, or "-" for standard input; no file = an empty request), sets "command" to <name>,
//                                     runs it, prints the reply as indented JSON (or writes it to -o); returns the exit code (0, 1 usage, 2 error)
// Relative paths inside the request are read from the request file's folder (the current folder for standard input).
using System;
using System.IO;
using System.Linq;
using UltrafastEngine.Models;
using UltrafastEngine.Serialization;

namespace UltrafastEngine.Api
{
    public static class CommandCli
    {
        public const string UsageLine = "usage: ultrafast command <name> [request.json | -] [-o out.json]    (ultrafast command --list: the available names)";

        public static int Run(string[] args, TextReader input, TextWriter output, TextWriter error)
        {
            if (args.Length > 0 && args[0] == "--list")
            {
                foreach (var n in Commands.Names()) output.WriteLine(n);
                return 0;
            }
            string outFile = null, name = null, file = null;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "-o" || args[i] == "--out")
                {
                    if (i + 1 >= args.Length) { error.WriteLine(UsageLine); return 1; }
                    outFile = args[++i];
                }
                else if (name == null) name = args[i];
                else if (file == null) file = args[i];
                else { error.WriteLine("unexpected argument '" + args[i] + "'. " + UsageLine); return 1; }
            }
            if (name == null) { error.WriteLine(UsageLine); return 1; }
            try
            {
                JsonObject req; string dir;
                if (file == null) { req = new JsonObject(); dir = Directory.GetCurrentDirectory(); }
                else if (file == "-") { req = JsonValue.Parse(input.ReadToEnd()).AsObject(); dir = Directory.GetCurrentDirectory(); }
                else { req = JsonValue.ParseFile(file).AsObject(); dir = Path.GetDirectoryName(Path.GetFullPath(file)); }
                if (req.Has("command") && !string.Equals(req.GetString("command", ""), name, StringComparison.OrdinalIgnoreCase))
                    throw new JsonException("the request file says \"command\": \"" + req.GetString("command", "") + "\" but the command line asks for \"" + name + "\". Remove the key from the file or use the same name.");
                req.Set("command", name);
                string text = Commands.Execute(req, dir).ToJson(true);
                if (outFile == null) output.WriteLine(text);
                else { File.WriteAllText(outFile, text + "\n"); output.WriteLine("wrote " + outFile); }
                return 0;
            }
            catch (Exception ex) when (ex is JsonException || ex is ModelException || ex is FileNotFoundException || ex is FormatException || ex is ArgumentException || ex is InvalidOperationException)
            {
                error.WriteLine("error: " + ex.Message);
                return 2;
            }
        }
    }
}
