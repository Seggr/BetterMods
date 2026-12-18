using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using Xunit;

namespace BetterMods.Tests
{
    /// <summary>
    /// Source-scan guard: the game logger treats its first argument as a composite format string, so
    /// variable text joined into it (<c>"text: " + x</c> or <c>$"text: {x}"</c>) drops the whole line
    /// when the text holds a brace. Variable text must go in as a format argument
    /// (<c>"text: {0}", x</c>) or be escaped with <c>.Replace("{", "{{").Replace("}", "}}")</c>
    /// (inline, or as an operand through a helper named <c>Escape*</c>).
    /// Comments and string literal contents are ignored; text inside a nested call's own argument
    /// list (<c>Escape("a" + b)</c>, <c>Lang.Get(..)</c>) is not inspected.
    /// </summary>
    internal static class LogFormatScanner
    {
        public const string Advice =
            "Pass variable text as a format argument (\"text: {0}\", x) or escape it with .Replace(\"{\", \"{{\").Replace(\"}\", \"}}\").";

        /// <summary>A game-logger call: `Logger.X(`, `Logger?.X(`, `logger.X(`.</summary>
        private static readonly Regex LogCall = new Regex(
            @"\b[Ll]ogger\s*\??\s*\.\s*(?<method>Error|Warning|Notification|Debug|VerboseDebug|Event|Fatal|Audit|Build|Chat)\s*\(",
            RegexOptions.Compiled);

        /// <summary>The brace-escaping form that makes joined text safe.</summary>
        private static readonly Regex EscapesBraces = new Regex(@"\.\s*Replace\s*\(\s*""\{""\s*,\s*""\{\{""\s*\)", RegexOptions.Compiled);

        /// <summary>A (blanked) string or char literal, including raw, verbatim and interpolated prefixes.</summary>
        private static readonly Regex Literal = new Regex(@"""""""[^""]*""""""|[@$]*""[^""\n]*""|'[^'\n]*'", RegexOptions.Compiled);

        /// <summary>An operand passed through a brace-escaping helper (`Escape(..)`, `Foo.EscapeBraces(..)`); call args are already `#`.</summary>
        private static readonly Regex EscapedOperand = new Regex(@"(?:[A-Za-z_]\w*\s*\.\s*)*Escape\w*\s*#", RegexOptions.Compiled);

        public static IEnumerable<string> Scan(string relativePath, string source)
        {
            source ??= "";
            string code = ClipLeakScanner.Blank(source);
            foreach (Match m in LogCall.Matches(code))
            {
                int start = m.Index + m.Length;
                int end = FirstArgumentEnd(code, start);
                if (end <= start) continue;

                string rawArg = source.Substring(start, end - start);
                if (EscapesBraces.IsMatch(rawArg)) continue;

                string problem = Problem(code.Substring(start, end - start));
                if (problem == null) continue;

                int line = 1;
                for (int i = 0; i < m.Index; i++) if (source[i] == '\n') line++;
                yield return relativePath.Replace('\\', '/') + ":" + line + ": Logger." + m.Groups["method"].Value + " " + problem + ". " + Advice;
            }
        }

        /// <summary>Index of the `,` or `)` that ends the first argument (depth 0), or -1.</summary>
        private static int FirstArgumentEnd(string code, int start)
        {
            int depth = 0;
            for (int i = start; i < code.Length; i++)
            {
                char c = code[i];
                if (c == '(' || c == '[' || c == '{') depth++;
                else if (c == ')' || c == ']' || c == '}')
                {
                    if (depth == 0) return c == ')' ? i : -1;
                    depth--;
                }
                else if (c == ',' && depth == 0) return i;
            }

            return -1;
        }

        /// <summary>
        /// Why the (blanked) first argument is unsafe, or null. Only the "visible" part is inspected:
        /// the top level and plain parenthesised groups, not a nested call's argument list, an indexer
        /// or a brace block.
        /// </summary>
        private static string Problem(string arg)
        {
            StringBuilder visible = new StringBuilder();
            Stack<bool> opaque = new Stack<bool>();
            bool concat = false;
            bool interpolated = false;

            for (int i = 0; i < arg.Length; i++)
            {
                char c = arg[i];
                bool hidden = opaque.Count > 0 && opaque.Peek();

                if (c == '(' || c == '[' || c == '{')
                {
                    bool isCall = c == '(' && PreviousIsCallee(arg, i);
                    opaque.Push(hidden || c != '(' || isCall);
                    if (!hidden) visible.Append(opaque.Peek() ? '#' : c);
                    continue;
                }

                if (c == ')' || c == ']' || c == '}')
                {
                    if (opaque.Count > 0) opaque.Pop();
                    if (!hidden) visible.Append(c == ')' ? ')' : '#');
                    continue;
                }

                if (hidden) continue;

                if (c == '$' && i + 1 < arg.Length && (arg[i + 1] == '"' || arg[i + 1] == '@')) interpolated = true;
                if (c == '+'
                    && !(i + 1 < arg.Length && (arg[i + 1] == '+' || arg[i + 1] == '='))
                    && !(i > 0 && arg[i - 1] == '+'))
                {
                    concat = true;
                }

                visible.Append(c);
            }

            if (interpolated) return "has an interpolated ($\"\") format string";
            if (!concat) return null;

            // Joining only literals and brace-escaped operands (`Escape(x)`, a helper doing the Replace) is
            // safe: drop those, plus signs, plain parens and whitespace.
            string rest = EscapedOperand.Replace(Literal.Replace(visible.ToString(), ""), "");
            rest = Regex.Replace(rest, @"[\s+()]", "");
            return rest.Length == 0 ? null : "joins non-literal text into its format string with +";
        }

        /// <summary>True when the `(` at <paramref name="at"/> opens a call's argument list (an identifier, `)`, `]` or `>` before it).</summary>
        private static bool PreviousIsCallee(string s, int at)
        {
            int i = at - 1;
            while (i >= 0 && char.IsWhiteSpace(s[i])) i--;
            if (i < 0) return false;
            char p = s[i];
            if (p == ')' || p == ']' || p == '>') return true;
            if (!(char.IsLetterOrDigit(p) || p == '_')) return false;

            // A keyword before `(` (`(string)x` casts are not keywords; `typeof`, `nameof` etc. are calls anyway).
            int end = i;
            while (i >= 0 && (char.IsLetterOrDigit(s[i]) || s[i] == '_')) i--;
            string word = s.Substring(i + 1, end - i);
            return word != "return" && word != "await" && word != "is" && word != "as";
        }
    }

    public class LogFormatGuardTests
    {
        /// <summary>The repo root: the first folder up from the test assembly (or this source file) with BetterMods.csproj and src.</summary>
        private static string RepoRoot([CallerFilePath] string thisFile = "")
        {
            foreach (string start in new[] { AppContext.BaseDirectory, Path.GetDirectoryName(thisFile) })
            {
                for (DirectoryInfo dir = string.IsNullOrEmpty(start) ? null : new DirectoryInfo(start); dir != null; dir = dir.Parent)
                {
                    if (File.Exists(Path.Combine(dir.FullName, "BetterMods.csproj")) && Directory.Exists(Path.Combine(dir.FullName, "src")))
                    {
                        return dir.FullName;
                    }
                }
            }

            throw new InvalidOperationException("Could not find the BetterMods repo root (BetterMods.csproj + src) above " + AppContext.BaseDirectory);
        }

        // ---------------------------------------------------------------- the real source

        [Fact]
        public void Src_HasNoJoinedTextInLogFormatStrings()
        {
            string root = RepoRoot();
            string src = Path.Combine(root, "src");
            string[] files = Directory.GetFiles(src, "*.cs", SearchOption.AllDirectories)
                .Where(f => !f.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(p => p == "bin" || p == "obj"))
                .ToArray();

            Assert.True(files.Length > 20, "found only " + files.Length + " source files under " + src);

            List<string> violations = new List<string>();
            foreach (string file in files)
            {
                string relative = Path.GetRelativePath(root, file).Replace('\\', '/');
                violations.AddRange(LogFormatScanner.Scan(relative, File.ReadAllText(file)));
            }

            Assert.True(violations.Count == 0,
                violations.Count + " log call(s) join text into the format string:" + Environment.NewLine + string.Join(Environment.NewLine, violations));
        }

        // ---------------------------------------------------------------- caught

        [Fact]
        public void Concat_WithVariable_IsCaught_WithFileAndLine()
        {
            const string code = "class X {\n  void F(string name) {\n    api.Logger.Warning(\"[BetterMods] failed: \" + name);\n  }\n}";

            string v = Assert.Single(LogFormatScanner.Scan("src/Foo.cs", code));
            Assert.StartsWith("src/Foo.cs:3: Logger.Warning ", v);
            Assert.Contains(LogFormatScanner.Advice, v);
        }

        [Theory]
        [InlineData("BetterModsModSystem.Logger?.Error($\"[BetterMods] bad {x}\");")]
        [InlineData("logger.Notification($@\"[BetterMods] bad {x}\");")]
        [InlineData("Logger.Debug(@$\"[BetterMods] bad {x}\");")]
        public void Interpolation_IsCaught(string code)
        {
            Assert.Contains("interpolated", Assert.Single(LogFormatScanner.Scan("src/Foo.cs", code)));
        }

        [Theory]
        [InlineData("Logger.Error(\"a\" + x);")]
        [InlineData("Logger.Event(x + \" done\");")]
        [InlineData("Logger.VerboseDebug((\"a\" + x).Trim());")]
        [InlineData("Logger.Fatal(\"a\" + ex.Message, 1);")]
        [InlineData("Logger.Audit(\"a\" + Path.GetFileName(p));")]
        [InlineData("Logger . Build ( \"a\" +\n x );")]
        [InlineData("Logger.Chat(\"a\" + (n + 1));")]
        [InlineData("Logger.Warning(\"a\" + Escape(x) + y);")]
        public void Concat_WithNonLiteral_IsCaught(string code)
        {
            Assert.Contains("joins non-literal text", Assert.Single(LogFormatScanner.Scan("src/Foo.cs", code)));
        }

        [Fact]
        public void MultiLineCall_ReportsTheLineOfTheCall()
        {
            const string code = "\n\nLogger.Warning(\n  \"a\"\n  + x);";
            Assert.StartsWith("src/Foo.cs:3:", Assert.Single(LogFormatScanner.Scan("src/Foo.cs", code)));
        }

        // ---------------------------------------------------------------- allowed

        [Theory]
        [InlineData("Logger.Warning(\"[BetterMods] failed: {0}\", name);")]
        [InlineData("Logger.Warning(\"[BetterMods] {0} of {1}\", a + b, c + \" x\");")]
        [InlineData("Logger.Warning(\"[BetterMods] part one, \" + \"part two {0}\", x);")]
        [InlineData("Logger.Warning(\"[BetterMods] \" + 'x');")]
        [InlineData("Logger.Warning((\"[BetterMods] a: \" + line).Replace(\"{\", \"{{\").Replace(\"}\", \"}}\"));")]
        [InlineData("Logger.Warning(Escape(\"[BetterMods] a: \" + line));")]
        [InlineData("Logger.Warning(\"[BetterMods] a: \" + Escape(e.Message));")]
        [InlineData("Logger.Warning(\"[BetterMods] a: \" + Text.EscapeBraces(e.Message) + \" end\");")]
        [InlineData("Logger.Warning(Lang.Get(\"key\", a + b));")]
        [InlineData("Logger.Warning(line);")]
        [InlineData("Logger.Error(ex);")]
        [InlineData("Logger.Warning(\"[BetterMods] {0}\", $\"x {y}\");")]
        [InlineData("Logger.Warning(\"[BetterMods] a + b {0}\", x);")]
        public void SafeForms_AreAllowed(string code)
        {
            Assert.Empty(LogFormatScanner.Scan("src/Foo.cs", code));
        }

        [Fact]
        public void CommentsAndStrings_AreIgnored()
        {
            const string code =
                "// Logger.Warning(\"a\" + x);\n" +
                "/* Logger.Error($\"a {x}\"); */\n" +
                "var s = \"Logger.Warning(\\\"a\\\" + x)\";\n";
            Assert.Empty(LogFormatScanner.Scan("src/Foo.cs", code));
        }

        [Fact]
        public void OtherReceivers_AreNotGameLoggers()
        {
            Assert.Empty(LogFormatScanner.Scan("src/Foo.cs", "Console.Error(\"a\" + x); sb.Debug(\"a\" + x); ModLogger.Warning(\"a\" + x);"));
        }
    }
}
