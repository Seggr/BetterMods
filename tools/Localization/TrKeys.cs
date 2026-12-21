using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace BetterMods.Localization
{
    /// <summary>One text the source asks <c>Tr</c> for.</summary>
    public sealed class TrKey
    {
        public string Key;
        public string Context;

        /// <summary>The English text; for a counted one its "other" form.</summary>
        public string English;

        /// <summary>The English "one" form, null for a plain text.</summary>
        public string One;

        /// <summary>Whether the text goes through string.Format, so braces mean placeholders.</summary>
        public bool Formatted;

        /// <summary>The argument numbers used, ascending.</summary>
        public int[] Placeholders;

        /// <summary>From a <c>// tr:</c> comment: a word to the translators.</summary>
        public string Note;

        /// <summary>From "max N" in that comment: the room of a fixed-width slot, in characters.</summary>
        public int? Max;

        /// <summary>file:line, relative to the repository.</summary>
        public readonly List<string> Used = new List<string>();

        public bool Counted => One != null;
    }

    /// <summary>
    /// The localization tooling, shared by <c>Strings.ps1</c> (which compiles this file with PowerShell's own
    /// Roslyn) and the unit tests: finds every key in the source and checks the language files against them.
    /// </summary>
    public sealed class TrKeys
    {
        /// <summary>
        /// Every language of the game's language selector (assets\game\lang\languages.json) but English, of all
        /// game versions BetterMods is built for: bg is in 1.22 only. Each must have a file in
        /// src\Localization\lang; a test and Strings.ps1 fail when one has not.
        /// </summary>
        public static readonly string[] Languages =
        {
            "ar", "be", "bg", "cs", "da", "de", "eo", "es-419", "es-es", "fi", "fr", "hu", "is", "it", "ja", "ko",
            "lt", "nl", "no", "pl", "pt-br", "pt-pt", "ru", "sk", "sr", "sv-se", "th", "tr", "uk", "vi", "zh-cn", "zh-tw"
        };

        private static readonly Regex Placeholder = new Regex(@"\{(\d+)\}", RegexOptions.CultureInvariant);
        private static readonly Regex Tag = new Regex(@"<[^<>]*>", RegexOptions.CultureInvariant);
        private static readonly Regex Word = new Regex(@"\p{L}{2}", RegexOptions.CultureInvariant);
        private static readonly Regex NoteComment = new Regex(@"//\s*tr:\s*(.+?)\s*$", RegexOptions.CultureInvariant);
        private static readonly Regex MaxHint = new Regex(@"\bmax (\d+)", RegexOptions.CultureInvariant);

        /// <summary>Calls that put a text on the screen, and the types and properties that carry one there.</summary>
        private static readonly HashSet<string> ScreenCalls = new HashSet<string>(StringComparer.Ordinal)
        {
            "AddButton", "AddDialogTitleBar", "AddDynamicText", "AddHoverText", "AddPrimaryButton", "AddRichtext", "AddSmallButton",
            "AddStaticText", "AddStaticTextAutoBoxSize", "AddStaticTextAutoFontSize", "AddText", "AddTextToggleButtons", "AddToggleButton",
            "RegisterHotKey", "SetNewText", "SetNewTextAsync", "SetPlaceHolderText", "ShowChatMessage", "TriggerIngameError",
            "GuiDialogConfirm", "GuiElementDynamicText", "GuiElementHoverText", "GuiElementStaticText", "GuiElementTextButton",
            "GuiScreenBetterModsConfirm", "GuiScreenBetterModsProgress", "GuiScreenBetterModsTextPrompt", "ModCardButton",
            "HoverText", "Label", "RightTopText", "Title", "Tooltip"
        };

        /// <summary>Names that are the same in every language, so they may stand in a screen call as they are.</summary>
        private static readonly string[] Names = { "BetterMods", "Vintage Story" };

        /// <summary>In source order: files by path, then lines.</summary>
        public readonly List<TrKey> Keys = new List<TrKey>();

        /// <summary>Calls that cannot be extracted or are wrong, and texts shown without <c>Tr</c>, as file:line: reason.</summary>
        public readonly List<string> Errors = new List<string>();

        private readonly Dictionary<string, TrKey> byKey = new Dictionary<string, TrKey>(StringComparer.Ordinal);

        public TrKey Find(string key) => byKey.TryGetValue(key, out TrKey found) ? found : null;

        // ---------------------------------------------------------------- extraction

        /// <summary>Reads every .cs file under <paramref name="root"/>\src.</summary>
        public static TrKeys FromRepository(string root)
        {
            TrKeys keys = new TrKeys();
            string source = Path.Combine(root, "src");
            foreach (string file in Directory.EnumerateFiles(source, "*.cs", SearchOption.AllDirectories)
                .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))
                .Where(f => !f.StartsWith("src/Localization/", StringComparison.Ordinal))
                .OrderBy(f => f, StringComparer.Ordinal))
            {
                keys.AddFile(file, File.ReadAllText(Path.Combine(root, file)));
            }

            return keys;
        }

        public void AddFile(string file, string code)
        {
            SyntaxNode root = CSharpSyntaxTree.ParseText(code, new CSharpParseOptions(LanguageVersion.Latest)).GetRoot();
            string[] lines = code.Replace("\r\n", "\n").Split('\n');

            foreach (MemberAccessExpressionSyntax access in root.DescendantNodes().OfType<MemberAccessExpressionSyntax>())
            {
                string method = access.Name.Identifier.ValueText;
                if (method != "T" && method != "C" && method != "N") continue;
                if (!IsTr(access.Expression)) continue;

                int line = access.GetLocation().GetLineSpan().StartLinePosition.Line;
                string where = file + ":" + (line + 1).ToString(CultureInfo.InvariantCulture);

                if (!(access.Parent is InvocationExpressionSyntax call) || call.Expression != access)
                {
                    Errors.Add(where + ": Tr." + method + " has to be called directly, its key cannot be found otherwise");
                    continue;
                }

                AddCall(method, call, where, NoteFor(lines, line));
            }

            FindUntranslated(root, file);
        }

        /// <summary>Screen code nothing calls any more; its words stay English. Take a method out before using it again.</summary>
        private static readonly HashSet<string> UnusedMethods = new HashSet<string> { "AddCommentsPanel" };

        /// <summary>
        /// Text literals given to a screen call directly, without <c>Tr</c>. It sees only what stands in the call
        /// itself (also in <c>? :</c>, <c>??</c> and <c>+</c>), not a text that comes from a variable or method.
        /// Words without a space or capital letter are element keys.
        /// </summary>
        private void FindUntranslated(SyntaxNode root, string file)
        {
            foreach (SyntaxNode node in root.DescendantNodes())
            {
                string name = null;
                IEnumerable<ExpressionSyntax> values = null;
                if (node is InvocationExpressionSyntax call)
                {
                    name = call.Expression is MemberAccessExpressionSyntax access ? access.Name.Identifier.ValueText
                        : call.Expression is MemberBindingExpressionSyntax binding ? binding.Name.Identifier.ValueText
                        : (call.Expression as SimpleNameSyntax)?.Identifier.ValueText;
                    values = call.ArgumentList.Arguments.Select(a => a.Expression);
                }
                else if (node is ObjectCreationExpressionSyntax creation)
                {
                    name = (creation.Type as SimpleNameSyntax)?.Identifier.ValueText;
                    values = creation.ArgumentList?.Arguments.Select(a => a.Expression);
                }
                else if (node is AssignmentExpressionSyntax assignment)
                {
                    name = assignment.Left is MemberAccessExpressionSyntax access ? access.Name.Identifier.ValueText
                        : (assignment.Left as SimpleNameSyntax)?.Identifier.ValueText;
                    values = new[] { assignment.Right };
                }

                if (name == null || values == null || !ScreenCalls.Contains(name)) continue;
                if (node.Ancestors().OfType<MethodDeclarationSyntax>().Any(m => UnusedMethods.Contains(m.Identifier.ValueText))) continue;
                foreach (ExpressionSyntax text in values.SelectMany(TextsIn).Where(IsUntranslated))
                {
                    int line = text.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
                    Errors.Add(file + ":" + line.ToString(CultureInfo.InvariantCulture) + ": " + name + " shows " + text + " without Tr");
                }
            }
        }

        private static IEnumerable<ExpressionSyntax> TextsIn(ExpressionSyntax expression)
        {
            switch (expression)
            {
                case ParenthesizedExpressionSyntax parenthesized: return TextsIn(parenthesized.Expression);
                case ConditionalExpressionSyntax choice: return TextsIn(choice.WhenTrue).Concat(TextsIn(choice.WhenFalse));
                case BinaryExpressionSyntax both when both.IsKind(SyntaxKind.AddExpression) || both.IsKind(SyntaxKind.CoalesceExpression):
                    return TextsIn(both.Left).Concat(TextsIn(both.Right));
                default: return new[] { expression };
            }
        }

        private static bool IsUntranslated(ExpressionSyntax expression)
        {
            string text = expression is InterpolatedStringExpressionSyntax interpolated
                ? string.Concat(interpolated.Contents.OfType<InterpolatedStringTextSyntax>().Select(t => t.TextToken.ValueText))
                : Literal(expression);
            if (text == null) return false;

            text = Tag.Replace(text, "");
            foreach (string name in Names) text = text.Replace(name, "");
            return Word.IsMatch(text) && (text.Trim().Contains(' ') || text.Any(char.IsUpper));
        }

        private static bool IsTr(ExpressionSyntax expression)
        {
            if (expression is IdentifierNameSyntax name) return name.Identifier.ValueText == "Tr";
            return expression is MemberAccessExpressionSyntax qualified && qualified.Name.Identifier.ValueText == "Tr";
        }

        private void AddCall(string method, InvocationExpressionSyntax call, string where, string note)
        {
            // T(text, args) - C(context, text, args) - N(count, one, other, args)
            SeparatedSyntaxList<ArgumentSyntax> arguments = call.ArgumentList.Arguments;
            int texts = method == "T" ? 1 : method == "C" ? 2 : 3;
            if (arguments.Count < texts)
            {
                Errors.Add(where + ": too few arguments for Tr." + method);
                return;
            }

            string[] values = new string[texts];
            for (int i = method == "N" ? 1 : 0; i < texts; i++)
            {
                values[i] = Literal(arguments[i].Expression);
                if (arguments[i].NameColon == null && values[i] != null) continue;

                Errors.Add(where + ": argument " + (i + 1).ToString(CultureInfo.InvariantCulture) + " of Tr." + method + " has to be a plain string literal");
                return;
            }

            int extra = arguments.Count - texts;
            TrKey key = new TrKey
            {
                Context = method == "C" ? values[0] : null,
                English = values[texts - 1],
                One = method == "N" ? values[1] : null,
                Formatted = method == "N" || extra > 0,
                Note = note
            };
            key.Key = key.Context == null ? key.English : key.Context + "||" + key.English;

            string problem = Problem(key, method, extra);
            if (problem != null)
            {
                Errors.Add(where + ": " + problem);
                return;
            }

            if (byKey.TryGetValue(key.Key, out TrKey known))
            {
                if (known.One != key.One || known.Formatted != key.Formatted)
                {
                    Errors.Add(where + ": the same text is used differently at " + known.Used[0] + " (Tr.T and Tr.N, two \"one\" forms, or with and without arguments)");
                    return;
                }
            }
            else
            {
                byKey.Add(key.Key, known = key);
                Keys.Add(key);
            }

            known.Used.Add(where);
            if (note != null && known.Note != note) known.Note = known.Note == null ? note : known.Note + "; " + note;
            foreach (Match max in MaxHint.Matches(note ?? ""))
            {
                int room = int.Parse(max.Groups[1].Value, CultureInfo.InvariantCulture);
                if (known.Max == null || room < known.Max) known.Max = room;
            }
        }

        private static string Problem(TrKey key, string method, int extra)
        {
            if (key.English.Trim().Length == 0 || (key.Context != null && key.Context.Trim().Length == 0)) return "empty text";
            if ((key.Context ?? "").Contains("||") || key.English.Contains("||") || (key.One ?? "").Contains("||")) return "\"||\" is reserved for the context";

            if (!key.Formatted)
            {
                key.Placeholders = Array.Empty<int>();
                return Placeholder.IsMatch(key.English) ? "the text has a placeholder but gets no arguments" : null;
            }

            key.Placeholders = PlaceholdersOf(key.English, out string bad);
            if (bad != null) return bad;

            HashSet<int> used = new HashSet<int>(key.Placeholders);
            if (key.One != null)
            {
                int[] one = PlaceholdersOf(key.One, out bad);
                if (bad != null) return bad;
                used.UnionWith(one);
                if (one.Any(i => i != 0 && !key.Placeholders.Contains(i))) return "the \"one\" form uses an argument the other form does not";
            }

            int given = extra + (method == "N" ? 1 : 0);
            if (used.Count > 0 && used.Max() >= given) return "the text asks for more arguments than it gets";
            for (int i = method == "N" ? 1 : 0; i < given; i++)
            {
                if (!used.Contains(i)) return "argument {" + i.ToString(CultureInfo.InvariantCulture) + "} is given but not used in the text";
            }

            return null;
        }

        /// <summary>The value of a string literal, or of several added up; null for anything else.</summary>
        private static string Literal(ExpressionSyntax expression)
        {
            switch (expression)
            {
                case LiteralExpressionSyntax literal when literal.IsKind(SyntaxKind.StringLiteralExpression):
                    return literal.Token.ValueText;

                case ParenthesizedExpressionSyntax parenthesized:
                    return Literal(parenthesized.Expression);

                case BinaryExpressionSyntax sum when sum.IsKind(SyntaxKind.AddExpression):
                    string left = Literal(sum.Left);
                    string right = Literal(sum.Right);
                    return left == null || right == null ? null : left + right;

                default:
                    return null;
            }
        }

        /// <summary>The <c>// tr:</c> comment on the call's first line, or alone on the line above it.</summary>
        private static string NoteFor(string[] lines, int line)
        {
            Match match = NoteComment.Match(lines[line]);
            if (!match.Success && line > 0 && lines[line - 1].TrimStart().StartsWith("//", StringComparison.Ordinal)) match = NoteComment.Match(lines[line - 1]);
            return match.Success ? match.Groups[1].Value : null;
        }

        /// <summary>The placeholder numbers of a format string; <paramref name="bad"/> says what is wrong with it, or null.</summary>
        private static int[] PlaceholdersOf(string text, out string bad)
        {
            string rest = text.Replace("{{", "").Replace("}}", "");
            int[] numbers = Placeholder.Matches(rest).Select(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)).Distinct().OrderBy(n => n).ToArray();

            bad = Placeholder.Replace(rest, "").IndexOfAny(new[] { '{', '}' }) >= 0
                ? "only {0}, {1}... may be in braces (write {{ and }} for a brace, format numbers before passing them)"
                : null;
            return numbers;
        }

        // ---------------------------------------------------------------- checking a language

        /// <summary>
        /// Everything wrong with a language file's text, empty when it is fine. Keys it does not have are not
        /// wrong; <see cref="Missing"/> lists them.
        /// </summary>
        public List<string> Check(string language, string json)
        {
            List<string> problems = new List<string>();

            TrCatalog file;
            try
            {
                file = TrCatalog.Parse(json);
            }
            catch (Exception e)
            {
                problems.Add("not a usable language file: " + e.Message);
                return problems;
            }

            foreach (string duplicate in file.Duplicates) problems.Add(Quote(duplicate) + ": more than once in the file");

            foreach (KeyValuePair<string, string> entry in file.Texts)
            {
                TrKey key = Find(entry.Key);
                if (key == null) problems.Add(Quote(entry.Key) + ": unknown key, no Tr call has this text");
                else if (key.Counted) problems.Add(Quote(entry.Key) + ": needs plural forms: " + string.Join(", ", PluralRules.Forms(language)));
                else CheckText(problems, Quote(entry.Key), key, entry.Value, countOptional: false);
            }

            foreach (KeyValuePair<string, Dictionary<string, string>> entry in file.Plurals)
            {
                TrKey key = Find(entry.Key);
                if (key == null)
                {
                    problems.Add(Quote(entry.Key) + ": unknown key, no Tr call has this text");
                    continue;
                }

                if (!key.Counted)
                {
                    problems.Add(Quote(entry.Key) + ": is a plain text, not a counted one");
                    continue;
                }

                string[] forms = PluralRules.Forms(language);
                if (!new HashSet<string>(forms).SetEquals(entry.Value.Keys))
                {
                    problems.Add(Quote(entry.Key) + ": has the forms " + string.Join(", ", entry.Value.Keys) + "; " + language + " needs exactly " + string.Join(", ", forms));
                }

                foreach (KeyValuePair<string, string> form in entry.Value)
                {
                    CheckText(problems, Quote(entry.Key) + " (" + form.Key + ")", key, form.Value,
                        countOptional: PluralRules.MeansOneNumber(language, form.Key));
                }
            }

            return problems;
        }

        private static void CheckText(List<string> problems, string label, TrKey key, string text, bool countOptional)
        {
            if (key.Formatted)
            {
                int[] numbers = PlaceholdersOf(text, out string bad);
                if (bad != null) problems.Add(label + ": " + bad);

                IEnumerable<int> wanted = key.Placeholders;
                IEnumerable<int> found = numbers;
                if (countOptional)
                {
                    wanted = wanted.Where(n => n != 0);
                    found = found.Where(n => n != 0);
                }

                if (!wanted.SequenceEqual(found)) problems.Add(label + ": placeholders differ from the English (" + Braces(key.Placeholders) + " there, " + Braces(numbers) + " here)");
            }
            else if (Count(text, '{') != Count(key.English, '{') || Count(text, '}') != Count(key.English, '}'))
            {
                problems.Add(label + ": braces differ from the English");
            }

            foreach (char c in new[] { '<', '>', '&' })
            {
                if (Count(text, c) > Count(key.English, c)) problems.Add(label + ": has a '" + c + "' the English does not have");
            }

            if (!Tags(text).SequenceEqual(Tags(key.English))) problems.Add(label + ": tags differ from the English");

            if (text.Any(char.IsSurrogate)) problems.Add(label + ": has a character above U+FFFF, the game cannot draw it");
            if (text.Any(c => char.IsControl(c) && c != '\n')) problems.Add(label + ": has a control character");

            char invisible = text.FirstOrDefault(c => CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.Format);
            if (invisible != default) problems.Add(label + ": has the invisible character " + CodePoint(invisible) + " (zero-width or text direction), the game cannot use it");

            char joined = text.FirstOrDefault(c => (c >= 0xFB50 && c <= 0xFDFF) || (c >= 0xFE70 && c <= 0xFEFC));
            if (joined != default) problems.Add(label + ": has the Arabic presentation form " + CodePoint(joined) + "; write plain letters (U+0600 to U+06FF) in reading order");

            // The code puts texts together, so a space or line break at an end belongs to it.
            if (Edge(text, start: true) != Edge(key.English, start: true) || Edge(text, start: false) != Edge(key.English, start: false))
            {
                problems.Add(label + ": starts or ends with different white space than the English");
            }
        }

        private static IEnumerable<string> Tags(string text) => Tag.Matches(text).Select(m => m.Value).OrderBy(t => t, StringComparer.Ordinal);

        private static int Count(string text, char c) => text.Count(x => x == c);

        private static string Edge(string text, bool start)
        {
            return start ? text.Substring(0, text.Length - text.TrimStart().Length) : text.Substring(text.TrimEnd().Length);
        }

        private static string CodePoint(char c) => "U+" + ((int)c).ToString("X4", CultureInfo.InvariantCulture);

        private static string Braces(int[] numbers) => numbers.Length == 0 ? "none" : string.Join(" ", numbers.Select(n => "{" + n.ToString(CultureInfo.InvariantCulture) + "}"));

        private static string Quote(string key)
        {
            key = key.Replace("\n", "\\n");
            return "\"" + (key.Length > 70 ? key.Substring(0, 67) + "..." : key) + "\"";
        }

        // ---------------------------------------------------------------- reports and files

        /// <summary>The keys a language file has no text for, in source order.</summary>
        public List<TrKey> Missing(string json)
        {
            TrCatalog file = TrCatalog.Parse(json);
            return Keys.Where(k => k.Counted ? !file.Plurals.ContainsKey(k.Key) : !file.Texts.ContainsKey(k.Key)).ToList();
        }

        /// <summary>Translations longer than their slot's "max N". Marks above or below a letter (Thai) take no room.</summary>
        public List<string> TooLong(string json)
        {
            TrCatalog file = TrCatalog.Parse(json);
            List<string> result = new List<string>();
            foreach (TrKey key in Keys.Where(k => k.Max != null))
            {
                IEnumerable<string> texts = key.Counted
                    ? file.Plurals.TryGetValue(key.Key, out Dictionary<string, string> forms) ? forms.Values : Enumerable.Empty<string>()
                    : file.Texts.TryGetValue(key.Key, out string text) ? new[] { text } : Enumerable.Empty<string>();
                int longest = texts.Select(t => t.Count(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)).DefaultIfEmpty(0).Max();
                if (longest > key.Max) result.Add(Quote(key.Key) + ": " + longest.ToString(CultureInfo.InvariantCulture) + " characters, room for about " + key.Max);
            }

            return result;
        }

        /// <summary>
        /// A language file's text with the filled-in entries of <paramref name="partJson"/> (null for none) added
        /// or replaced, in source order. Unknown keys are kept, at the end, for <see cref="Check"/> to report.
        /// </summary>
        public string Merge(string json, string partJson)
        {
            TrCatalog file = TrCatalog.Parse(json);
            if (partJson != null)
            {
                TrCatalog part = TrCatalog.Parse(partJson);
                foreach (KeyValuePair<string, string> entry in part.Texts) file.Texts[entry.Key] = entry.Value;
                foreach (KeyValuePair<string, Dictionary<string, string>> entry in part.Plurals) file.Plurals[entry.Key] = entry.Value;
            }

            IEnumerable<string> order = Keys.Select(k => k.Key)
                .Concat(file.Texts.Keys.Concat(file.Plurals.Keys).Where(k => Find(k) == null).OrderBy(k => k, StringComparer.Ordinal));
            return WriteJson(writer =>
            {
                writer.WriteStartObject();
                foreach (string key in order)
                {
                    if (file.Texts.TryGetValue(key, out string text)) writer.WriteString(key, text);
                    if (file.Plurals.TryGetValue(key, out Dictionary<string, string> forms)) WriteForms(writer, key, forms.Keys, form => forms[form]);
                }

                writer.WriteEndObject();
            });
        }

        /// <summary>A language file of only <paramref name="keys"/>, every text empty: to fill in and merge.</summary>
        public static string Blank(string language, IEnumerable<TrKey> keys)
        {
            return WriteJson(writer =>
            {
                writer.WriteStartObject();
                foreach (TrKey key in keys)
                {
                    if (key.Counted) WriteForms(writer, key.Key, PluralRules.Forms(language), _ => "");
                    else writer.WriteString(key.Key, "");
                }

                writer.WriteEndObject();
            });
        }

        /// <summary>The template: every given key with all a translator needs to know. <paramref name="gameKeys"/> may be null.</summary>
        public static string Template(IEnumerable<TrKey> keys, IDictionary<string, string> gameKeys)
        {
            return WriteJson(writer =>
            {
                writer.WriteStartArray();
                foreach (TrKey key in keys)
                {
                    writer.WriteStartObject();
                    writer.WriteString("key", key.Key);
                    if (key.Context != null)
                    {
                        writer.WriteString("context", key.Context);
                        writer.WriteString("english", key.English);
                    }

                    if (key.Counted) WriteForms(writer, "plural", new[] { "one", "other" }, form => form == "one" ? key.One : key.English);
                    if (key.Placeholders.Length > 0) writer.WriteString("placeholders", Braces(key.Placeholders));
                    if (key.Max != null) writer.WriteNumber("max", key.Max.Value);
                    if (key.Note != null) writer.WriteString("note", key.Note);
                    if (gameKeys != null && gameKeys.TryGetValue(key.Key, out string gameKey)) writer.WriteString("gameKey", gameKey);
                    writer.WriteStartArray("used");
                    foreach (string used in key.Used) writer.WriteStringValue(used);
                    writer.WriteEndArray();
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
            });
        }

        private static void WriteForms(Utf8JsonWriter writer, string name, IEnumerable<string> forms, Func<string, string> text)
        {
            string[] order = { PluralRules.Zero, PluralRules.One, PluralRules.Two, PluralRules.Few, PluralRules.Many, PluralRules.Other };
            writer.WriteStartObject(name);
            foreach (string form in forms.OrderBy(f => Array.IndexOf(order, f))) writer.WriteString(form, text(form));
            writer.WriteEndObject();
        }

        private static string WriteJson(Action<Utf8JsonWriter> write)
        {
            using MemoryStream stream = new MemoryStream();
            using (Utf8JsonWriter writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
            {
                write(writer);
            }

            return Encoding.UTF8.GetString(stream.ToArray()).Replace("\r\n", "\n") + "\n";
        }
    }
}
