// UserFacingTextTests.cs -- the text a user or an agent reads must not carry internal project bookkeeping: work-package tags ("WP B3"), the
// words "work package" and decision identifiers ("decision E8"). Scanned: the documentation (not docs/design, not *.internal.md), READMEs,
// plugins/CLAUDE.md, the string literals of every C# source (messages, warnings, exceptions, test attributes that feed the validation
// matrix), the Python sources of the package and the plugins, the paper replications (scripts and checks.json) and the built-in catalogue
// files. C# comments are not scanned; a string literal is found by a small tokenizer (SplitLiterals).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace UltrafastEngine.Tests
{
    [TestArea("User-facing text carries no internal planning tags")]
    public class UserFacingTextTests
    {
        // a work-package tag: "WP B3", "WP-A2", "WP P11", "WP MB4", "WP fix-8a"
        private static readonly Regex WorkPackageTag = new Regex(@"\bWP(?:[ -]?[A-Z]{0,2}\d+|[ -]fix)", RegexOptions.CultureInvariant);
        private static readonly Regex WorkPackageWords = new Regex(@"work[ -]packages?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        // a decision id: "decision D5", "Decision V1", "decision 12", "decision Ph6"; the word "decision" alone is fine
        private static readonly Regex DecisionId = new Regex(@"decision [A-Z][A-Za-z]?\d+|decision \d+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly string[] SkipDirs = { "bin", "obj", ".git", ".venv", "node_modules", "third_party", "site", "artifacts", "dist", "design", "results", "__pycache__", "lib" };

        private static IEnumerable<string> Files(string root, string sub, string pattern, bool recursive = true)
        {
            var start = Path.Combine(root, sub);
            if (!Directory.Exists(start)) yield break;
            var stack = new Stack<string>();
            stack.Push(start);
            while (stack.Count > 0)
            {
                var d = stack.Pop();
                foreach (var f in Directory.GetFiles(d, pattern)) if (!f.EndsWith(".internal.md", StringComparison.Ordinal)) yield return f;
                if (!recursive) continue;
                foreach (var s in Directory.GetDirectories(d))
                    if (!SkipDirs.Contains(Path.GetFileName(s))) stack.Push(s);
            }
        }

        /// <summary>The string literals of a C# source (regular, verbatim, interpolated, raw); comments and character literals are left out.
        /// Returns (line, text) pairs.</summary>
        internal static List<(int Line, string Text)> SplitLiterals(string src)
        {
            var res = new List<(int, string)>();
            int i = 0, n = src.Length, line = 1;
            while (i < n)
            {
                char c = src[i];
                if (c == '\n') { line++; i++; continue; }
                if (c == '/' && i + 1 < n && src[i + 1] == '/') { while (i < n && src[i] != '\n') i++; continue; }
                if (c == '/' && i + 1 < n && src[i + 1] == '*')
                {
                    i += 2;
                    while (i + 1 < n && !(src[i] == '*' && src[i + 1] == '/')) { if (src[i] == '\n') line++; i++; }
                    i += 2; continue;
                }
                if (c == '\'')   // character literal: '"', '\'', '\\', 'x'
                {
                    i++;
                    while (i < n && src[i] != '\'') { if (src[i] == '\\') i++; i++; }
                    i++; continue;
                }
                bool verbatim = false;
                int j = i;
                while (j < n && (src[j] == '$' || src[j] == '@')) { if (src[j] == '@') verbatim = true; j++; }
                if (j < n && src[j] == '"')
                {
                    int startLine = line;
                    var sb = new StringBuilder();
                    int quotes = 0;
                    while (j + quotes < n && src[j + quotes] == '"') quotes++;
                    if (quotes >= 3 && !verbatim)   // raw string literal
                    {
                        j += quotes;
                        var close = new string('"', quotes);
                        int end = src.IndexOf(close, j, StringComparison.Ordinal);
                        if (end < 0) end = n;
                        var body = src.Substring(j, end - j);
                        foreach (var ch in body) if (ch == '\n') line++;
                        res.Add((startLine, body));
                        i = Math.Min(n, end + quotes); continue;
                    }
                    j++;
                    while (j < n)
                    {
                        char d = src[j];
                        if (d == '\n') line++;
                        if (verbatim) { if (d == '"') { if (j + 1 < n && src[j + 1] == '"') { sb.Append('"'); j += 2; continue; } break; } }
                        else { if (d == '\\' && j + 1 < n) { sb.Append(src[j + 1]); j += 2; continue; } if (d == '"') break; if (d == '\n') break; }
                        sb.Append(d); j++;
                    }
                    res.Add((startLine, sb.ToString()));
                    i = j + 1; continue;
                }
                i = j > i ? j : i + 1;
            }
            return res;
        }

        private static IEnumerable<string> Offences(string text)
        {
            foreach (var re in new[] { WorkPackageTag, WorkPackageWords, DecisionId })
                foreach (Match m in re.Matches(text)) yield return m.Value;
        }

        private static string Rel(string root, string path) => path.Substring(root.Length).TrimStart('/', '\\');

        private static void ScanWholeFile(string root, string path, List<string> found)
        {
            int ln = 0;
            foreach (var l in File.ReadLines(path))
            {
                ln++;
                foreach (var o in Offences(l)) found.Add(Rel(root, path) + ":" + ln + " \"" + o + "\"");
            }
        }

        private static void ScanCSharp(string root, string path, List<string> found)
        {
            if (Path.GetFileName(path) == "UserFacingTextTests.cs") return;   // holds the patterns themselves
            foreach (var (line, text) in SplitLiterals(File.ReadAllText(path)))
                foreach (var o in Offences(text)) found.Add(Rel(root, path) + ":" + line + " \"" + o + "\"");
        }

        [Test(Category = "docs", Reference = "text written for users names what a thing does, not the project plan that produced it", Tolerance = "exact")]
        public void UserFacingText_HasNoWorkPackageOrDecisionTags()
        {
            var root = SchemaTests.RepoRoot();
            if (root == null) Assert.Skip("repository not found");
            var found = new List<string>();

            // documentation (docs/design and *.internal.md are the internal record and stay out), READMEs, plugin notes
            foreach (var f in Files(root, "docs", "*.md")) ScanWholeFile(root, f, found);
            foreach (var f in Files(root, "plugins", "*.md")) ScanWholeFile(root, f, found);
            foreach (var f in Files(root, "", "README*.md", recursive: false)) ScanWholeFile(root, f, found);
            foreach (var f in Files(root, "python", "README*.md")) ScanWholeFile(root, f, found);
            foreach (var f in Files(root, "tests", "*.md")) ScanWholeFile(root, f, found);

            // string literals: messages, warnings, exceptions, test attributes (the validation matrix), the CLI
            foreach (var sub in new[] { "src", "plugins", "tests", "tools" })
                foreach (var f in Files(root, sub, "*.cs")) ScanCSharp(root, f, found);

            // Python sources of the package and the plugins, and the paper replications
            foreach (var f in Files(root, Path.Combine("python", "src"), "*.py")) ScanWholeFile(root, f, found);
            foreach (var f in Files(root, "plugins", "*.py")) ScanWholeFile(root, f, found);
            foreach (var f in Files(root, Path.Combine("docs", "papers"), "*.py")) ScanWholeFile(root, f, found);
            foreach (var f in Files(root, Path.Combine("docs", "papers"), "checks.json")) ScanWholeFile(root, f, found);

            // the built-in catalogue files (they feed docs/reference/materials-catalogue.md)
            foreach (var f in Files(root, Path.Combine("src", "UltrafastEngine.Core", "Data"), "*.json")) ScanWholeFile(root, f, found);

            Assert.True(found.Count == 0, found.Count + " internal tags in user-facing text (say what the thing does instead):\n  " + string.Join("\n  ", found.Take(150)));
        }

        [Test(Category = "docs", Reference = "the scanner itself", Tolerance = "exact")]
        public void TagScanner_FindsTagsAndLeavesPlainWordsAlone()
        {
            foreach (var bad in new[] { "WP B3", "WP-A2", "WP P11", "WP MB4", "WP fix-8a", "(work package K9)", "Work-package plan", "decision E19", "Decision V1", "decision Ph6" })
                Assert.True(Offences(bad).Any(), "flagged: " + bad);
            foreach (var good in new[] { "the decision to stop is taken by the user", "a good WPM value", "decisions are logged", "owner decides", "an ordinary package of work" })
                Assert.True(!Offences(good).Any(), "not flagged: " + good);

            var lit = SplitLiterals("var a = \"WP B3\"; // WP B4 in a comment\nvar b = @\"x\"\"y WP C1\"; char q = '\"'; /* WP D1 */ var c = \"ok\";");
            Assert.Equal(3, lit.Count);
            Assert.True(lit[0].Text == "WP B3" && lit[1].Text.Contains("WP C1") && lit[2].Text == "ok", "literals, not comments or characters");
            Assert.Equal(2, lit[1].Line);
        }
    }
}
