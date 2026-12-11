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
    /// Source-scan guard against the clip leak: interactive vanilla elements built or added inside a
    /// <c>BeginClip</c>/<c>EndClip</c> keep reacting to the mouse outside the clip. Every interactive
    /// row in a clipped list must go through <c>BetterMods.Gui.ClippedList</c> / <c>ClippedControls</c>.
    /// Comments and string literals are ignored.
    /// </summary>
    internal static class ClipLeakScanner
    {
        public const string ClippedListPath = "src/Gui/ClippedList.cs";
        public const string MenuLayoutPath = "src/Gui/MenuLayout.cs";
        public const string FreshTexturePath = "src/Gui/FreshTexture.cs";

        public const string TextureAdvice =
            "Redraw through BetterMods.Gui.FreshTexture.Upload (src/Gui/FreshTexture.cs): it uploads into a new GL texture every time, avoiding Komet's stale in-place texture update.";

        /// <summary>The raw texture uploads that may only live in FreshTexture.cs.</summary>
        private static readonly Regex TextureUpload = new Regex(@"\b(generateTexture|LoadOrUpdateCairoTexture)\s*\(", RegexOptions.Compiled);

        public const string ModCompatPath = "src/Compat/ModCompat.cs";

        public const string CompatAdvice =
            "Route other-mod checks through BetterMods.Compat.ModCompat (gated, logged workaround rule).";

        /// <summary>Direct other-mod lookups on the mod loader, which may only live in ModCompat.cs.</summary>
        private static readonly Regex OtherModCheck = new Regex(@"(?<call>\bIsModEnabled|\.\s*GetMod)\s*\(", RegexOptions.Compiled);

        public const string Advice =
            "Use BetterMods.Gui.ClippedList / ClippedControls (src/Gui/ClippedList.cs, src/Gui/ClippedControls.cs) instead.";

        /// <summary>
        /// A guarded type, optionally namespace-qualified, captured as "type" (unqualified). Container is
        /// allowed in ClippedList.cs, TextButton in MenuLayout.cs outside a clip, the rest nowhere. The
        /// Clipped* subclasses (GuiElementClippedTextInput, ...) do not match.
        /// </summary>
        private const string TypeRx = @"(?:global::)?(?:[A-Za-z_]\w*\s*\.\s*)*(?<type>GuiElement(?:TextInput|NumberInput|Switch|Slider|DropDown|Container|TextButton))\b";

        /// <summary>`new GuiElementX(`.</summary>
        private static readonly Regex ExplicitNew = new Regex(@"\bnew\s+" + TypeRx + @"\s*\(", RegexOptions.Compiled);

        /// <summary>
        /// A declaration of a guarded type initialised with a target-typed `new(`: local or field
        /// (`T x = new(`), auto-property (`T X { get; } = new(`), expression-bodied property or method
        /// (`T X => new(`, `T M(..) => new(`), getter (`T X { get => new(`).
        /// </summary>
        private static readonly Regex DeclaredTargetTypedNew = new Regex(
            TypeRx + @"\??\s+@?[A-Za-z_]\w*\s*(?:<[^<>]*>\s*)?(?:\([^()]*\)\s*)?(?:(?:\{[^{}]*\}\s*)?=|=>|\{\s*get\s*=>)\s*new\s*\(",
            RegexOptions.Compiled);

        /// <summary>A name declared with a guarded type: local, field, property, parameter (out/ref included).</summary>
        private static readonly Regex DeclaredName = new Regex(TypeRx + @"\??\s+(?<name>@?[A-Za-z_]\w*)\s*(?=[;,=)\]{])", RegexOptions.Compiled);

        /// <summary>A method or property returning a guarded type, up to the `{` of its body.</summary>
        private static readonly Regex ReturningMember = new Regex(
            TypeRx + @"\??\s+@?[A-Za-z_]\w*\s*(?:<[^<>]*>\s*)?(?:\([^()]*\)\s*)?(?:where\b[^{;]*)?\{",
            RegexOptions.Compiled);

        private static readonly Regex ReturnTargetTypedNew = new Regex(@"\breturn\s+new\s*\(", RegexOptions.Compiled);

        /// <summary>`Activator.CreateInstance(typeof(T)` / `AccessTools.CreateInstance(typeof(T)` and the generic `&lt;T&gt;(` forms.</summary>
        private static readonly Regex ReflectionCreate = new Regex(
            @"\b(?<api>Activator|AccessTools)\s*\.\s*CreateInstance\s*(?:<\s*" + TypeRx + @"\s*>\s*\(|\(\s*typeof\s*\(\s*" + TypeRx + @"\s*\))",
            RegexOptions.Compiled);

        /// <summary>Words that may stand before `x = new(` in a statement (so it is an assignment, not a declaration of another type).</summary>
        private static readonly HashSet<string> StatementWords = new HashSet<string>(StringComparer.Ordinal) { "else", "do", "return", "await", "yield" };
        private static readonly Regex BeginClip = new Regex(@"\.\s*BeginClip\s*\(", RegexOptions.Compiled);
        private static readonly Regex EndClip = new Regex(@"\bEndClip\s*\(", RegexOptions.Compiled);

        public static readonly string[] ForbiddenInClip =
        {
            "AddTextInput", "AddNumberInput", "AddSwitch", "AddSlider", "AddDropDown",
            "AddButton", "AddSmallButton", "AddToggleButton", "AddTextArea", "AddInteractiveElement"
        };

        private static readonly Regex ClipAdd = new Regex(@"\b(" + string.Join("|", ForbiddenInClip) + @")\s*\(", RegexOptions.Compiled);

        /// <summary>
        /// Violations in one file, as "path:line: what. advice". <paramref name="relativePath"/> is
        /// repo-relative with forward slashes (e.g. "src/Gui/ConfigEditor.cs").
        /// </summary>
        public static List<string> Scan(string relativePath, string source)
        {
            string path = relativePath.Replace('\\', '/');
            string code = Blank(source ?? "");
            List<string> violations = new List<string>();
            List<(int Start, int End)> clips = ClipRegions(code);

            bool isClippedList = string.Equals(path, ClippedListPath, StringComparison.OrdinalIgnoreCase);
            bool isMenuLayout = string.Equals(path, MenuLayoutPath, StringComparison.OrdinalIgnoreCase);

            // Rules a/b/c: where each guarded type may be created, by any spelling of the creation.
            void Created(int index, string type, string how)
            {
                string why = WhyForbidden(type, isClippedList, isMenuLayout, InClip(clips, index));
                if (why != null) violations.Add(Report(path, code, index, how + " - " + why));
            }

            foreach (Match m in ExplicitNew.Matches(code))
            {
                string type = m.Groups["type"].Value;
                Created(m.Index, type, "'new " + type + "('");
            }

            foreach (Match m in DeclaredTargetTypedNew.Matches(code))
            {
                string type = m.Groups["type"].Value;
                Created(m.Index, type, "target-typed 'new(' creating a " + type);
            }

            // `x = new(` / `this.x = new(` where x was declared (anywhere in the file) with a guarded type -
            // fields set in a constructor, out parameters, locals assigned after their declaration.
            Dictionary<string, string> names = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (Match m in DeclaredName.Matches(code)) names[m.Groups["name"].Value.TrimStart('@')] = m.Groups["type"].Value;

            foreach (KeyValuePair<string, string> name in names)
            {
                Regex assign = new Regex(@"(?<![\w.@])(?:this\s*\.\s*)?@?" + Regex.Escape(name.Key) + @"\s*=\s*new\s*\(");
                foreach (Match m in assign.Matches(code))
                {
                    if (IsDeclarationOfOtherType(code, m.Index)) continue;
                    Created(m.Index, name.Value, "target-typed 'new(' assigned to " + name.Key + " (a " + name.Value + ")");
                }
            }

            // `return new(` inside a member whose return type is guarded.
            foreach (Match m in ReturningMember.Matches(code))
            {
                int open = m.Index + m.Length - 1;
                int close = MatchingBrace(code, open);
                foreach (Match r in ReturnTargetTypedNew.Matches(code.Substring(open, close - open)))
                {
                    string type = m.Groups["type"].Value;
                    Created(open + r.Index, type, "target-typed 'return new(' creating a " + type);
                }
            }

            foreach (Match m in ReflectionCreate.Matches(code))
            {
                string type = m.Groups["type"].Value;
                Created(m.Index, type, "'" + m.Groups["api"].Value + ".CreateInstance' of " + type);
            }

            if (!isClippedList)
            {
                foreach ((int start, int end) in clips)
                {
                    foreach (Match m in ClipAdd.Matches(code.Substring(start, end - start)))
                    {
                        violations.Add(Report(path, code, start + m.Index, "'" + m.Groups[1].Value + "(' between BeginClip( and EndClip("));
                    }
                }
            }

            // Texture rule: every redraw goes through FreshTexture.Upload.
            if (!string.Equals(path, FreshTexturePath, StringComparison.OrdinalIgnoreCase))
            {
                foreach (Match m in TextureUpload.Matches(code))
                {
                    violations.Add(Report(path, code, m.Index, "'" + m.Groups[1].Value + "(' outside " + FreshTexturePath, TextureAdvice));
                }
            }

            // Compat rule: other-mod checks go through ModCompat (gated on the mod, logged per workaround).
            if (!string.Equals(path, ModCompatPath, StringComparison.OrdinalIgnoreCase))
            {
                foreach (Match m in OtherModCheck.Matches(code))
                {
                    string call = Regex.Replace(m.Groups["call"].Value, @"\s+", "");
                    violations.Add(Report(path, code, m.Index, "'" + call + "(' outside " + ModCompatPath, CompatAdvice));
                }
            }

            // A declaration `T x = new(` is seen both as a declaration and as an assignment to x.
            return violations.Distinct().ToList();
        }

        /// <summary>Null when <paramref name="type"/> may be created here, else why not.</summary>
        private static string WhyForbidden(string type, bool isClippedList, bool isMenuLayout, bool inClip)
        {
            switch (type)
            {
                case "GuiElementContainer":
                    return isClippedList ? null : "outside " + ClippedListPath;
                case "GuiElementTextButton":
                    if (!isMenuLayout) return "outside " + MenuLayoutPath;
                    return inClip ? "inside a BeginClip/EndClip region" : null;
                default:
                    return "vanilla interactive control built directly";
            }
        }

        /// <summary>
        /// True when the `x = new(` at <paramref name="index"/> declares x with some other type
        /// (`string x = new(`): the token before x is a type name rather than a statement start.
        /// </summary>
        private static bool IsDeclarationOfOtherType(string code, int index)
        {
            int i = index - 1;
            while (i >= 0 && char.IsWhiteSpace(code[i])) i--;
            if (i < 0) return false;

            char c = code[i];
            if (c == '>' || c == ']' || c == '?') return true;
            if (!(char.IsLetterOrDigit(c) || c == '_')) return false;

            int end = i + 1;
            while (i >= 0 && (char.IsLetterOrDigit(code[i]) || code[i] == '_')) i--;
            return !StatementWords.Contains(code.Substring(i + 1, end - i - 1));
        }

        /// <summary>Index of the `}` closing the `{` at <paramref name="open"/>, or the end of the code.</summary>
        private static int MatchingBrace(string code, int open)
        {
            int depth = 0;
            for (int i = open; i < code.Length; i++)
            {
                if (code[i] == '{') depth++;
                else if (code[i] == '}' && --depth == 0) return i;
            }

            return code.Length;
        }

        /// <summary>Each region from a ".BeginClip(" to the next "EndClip(" (or the end of the file).</summary>
        private static List<(int Start, int End)> ClipRegions(string code)
        {
            List<(int, int)> regions = new List<(int, int)>();
            foreach (Match begin in BeginClip.Matches(code))
            {
                int from = begin.Index + begin.Length;
                Match end = EndClip.Match(code, from);
                regions.Add((from, end.Success ? end.Index : code.Length));
            }

            return regions;
        }

        private static bool InClip(List<(int Start, int End)> clips, int index) => clips.Any(c => index >= c.Start && index < c.End);

        private static string Report(string path, string code, int index, string what, string advice = Advice)
        {
            int line = 1;
            for (int i = 0; i < index; i++)
            {
                if (code[i] == '\n') line++;
            }

            return path + ":" + line + ": " + what + ". " + advice;
        }

        /// <summary>
        /// The source with comments and string/char literal contents replaced by spaces (newlines kept,
        /// so offsets and line numbers still match the file).
        /// </summary>
        public static string Blank(string s)
        {
            StringBuilder sb = new StringBuilder(s);
            int i = 0;
            void Clear(int at)
            {
                if (sb[at] != '\n' && sb[at] != '\r') sb[at] = ' ';
            }

            while (i < s.Length)
            {
                char c = s[i];
                char next = i + 1 < s.Length ? s[i + 1] : '\0';

                if (c == '/' && next == '/')
                {
                    while (i < s.Length && s[i] != '\n') Clear(i++);
                }
                else if (c == '/' && next == '*')
                {
                    Clear(i++);
                    Clear(i++);
                    while (i < s.Length && !(s[i] == '*' && i + 1 < s.Length && s[i + 1] == '/')) Clear(i++);
                    if (i < s.Length) { Clear(i++); Clear(i++); }
                }
                else if (c == '"' && next == '"' && i + 2 < s.Length && s[i + 2] == '"')
                {
                    // raw string literal: """ ... """
                    i += 3;
                    while (i < s.Length && !(s[i] == '"' && i + 2 < s.Length && s[i + 1] == '"' && s[i + 2] == '"')) Clear(i++);
                    i = Math.Min(s.Length, i + 3);
                }
                else if (c == '"')
                {
                    bool verbatim = (i > 0 && s[i - 1] == '@') || (i > 1 && s[i - 1] == '$' && s[i - 2] == '@');
                    i++;
                    while (i < s.Length)
                    {
                        if (verbatim && s[i] == '"' && i + 1 < s.Length && s[i + 1] == '"') { Clear(i++); Clear(i++); continue; }
                        if (s[i] == '"') { i++; break; }
                        if (!verbatim && s[i] == '\\' && i + 1 < s.Length) { Clear(i++); Clear(i++); continue; }
                        if (!verbatim && s[i] == '\n') break;
                        Clear(i++);
                    }
                }
                else if (c == '\'')
                {
                    i++;
                    while (i < s.Length && s[i] != '\'' && s[i] != '\n')
                    {
                        if (s[i] == '\\' && i + 1 < s.Length) Clear(i++);
                        Clear(i++);
                    }

                    if (i < s.Length && s[i] == '\'') i++;
                }
                else
                {
                    i++;
                }
            }

            return sb.ToString();
        }
    }

    public class ClipLeakGuardTests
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
        public void Src_HasNoClipLeakViolations()
        {
            string root = RepoRoot();
            string src = Path.Combine(root, "src");
            string[] files = Directory.GetFiles(src, "*.cs", SearchOption.AllDirectories)
                .Where(f => !f.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(p => p == "bin" || p == "obj"))
                .ToArray();

            Assert.True(files.Length > 20, "found only " + files.Length + " source files under " + src);
            Assert.True(File.Exists(Path.Combine(root, "src", "Gui", "ClippedList.cs")), "src/Gui/ClippedList.cs is missing");
            Assert.True(File.Exists(Path.Combine(root, "src", "Gui", "ClippedControls.cs")), "src/Gui/ClippedControls.cs is missing");
            Assert.True(File.Exists(Path.Combine(root, "src", "Gui", "FreshTexture.cs")), "src/Gui/FreshTexture.cs is missing");
            Assert.True(File.Exists(Path.Combine(root, "src", "Compat", "ModCompat.cs")), "src/Compat/ModCompat.cs is missing");

            List<string> violations = new List<string>();
            foreach (string file in files)
            {
                string relative = Path.GetRelativePath(root, file).Replace('\\', '/');
                violations.AddRange(ClipLeakScanner.Scan(relative, File.ReadAllText(file)));
            }

            Assert.True(violations.Count == 0,
                violations.Count + " source guard violation(s) (clip leak / texture upload / compat):" + Environment.NewLine + string.Join(Environment.NewLine, violations));
        }

        // ---------------------------------------------------------------- rule a: GuiElementContainer

        [Fact]
        public void RuleA_NewContainer_OutsideClippedList_IsCaught()
        {
            const string code = "class X {\n  void F() {\n    var c = new GuiElementContainer(api, bounds);\n  }\n}";

            string v = Assert.Single(ClipLeakScanner.Scan("src/Gui/ConfigEditor.cs", code));
            Assert.StartsWith("src/Gui/ConfigEditor.cs:3:", v);
            Assert.Contains("GuiElementContainer", v);
            Assert.Contains(ClipLeakScanner.Advice, v);
        }

        [Fact]
        public void RuleA_NewContainer_InClippedList_IsAllowed()
        {
            Assert.Empty(ClipLeakScanner.Scan(ClipLeakScanner.ClippedListPath, "var c = new GuiElementContainer(api, bounds);"));
            Assert.Empty(ClipLeakScanner.Scan("src\\Gui\\ClippedList.cs", "var c = new GuiElementContainer (api, bounds);"));
        }

        // ---------------------------------------------------------------- rule b: vanilla controls

        [Theory]
        [InlineData("TextInput")]
        [InlineData("NumberInput")]
        [InlineData("Switch")]
        [InlineData("Slider")]
        [InlineData("DropDown")]
        public void RuleB_NewVanillaControl_IsCaughtAnywhere(string kind)
        {
            string code = "\n\nvar e = new GuiElement" + kind + " (api, bounds);";

            foreach (string path in new[] { "src/Gui/ConfigEditor.cs", ClipLeakScanner.ClippedListPath, ClipLeakScanner.MenuLayoutPath, "src/Gui/ClippedControls.cs" })
            {
                string v = Assert.Single(ClipLeakScanner.Scan(path, code));
                Assert.StartsWith(path + ":3:", v);
                Assert.Contains("GuiElement" + kind, v);
            }
        }

        [Fact]
        public void RuleB_ClippedSubclassesAndBaseCalls_AreNotCaught()
        {
            const string code = "var e = new GuiElementClippedTextInput(api, b, f, font);\n"
                + "class GuiElementClippedSwitch : GuiElementSwitch { public GuiElementClippedSwitch() : base(api, t, b, 1) {} }";

            Assert.Empty(ClipLeakScanner.Scan("src/Gui/ClippedControls.cs", code));
        }

        // ---------------------------------------------------------------- rule c: GuiElementTextButton

        [Fact]
        public void RuleC_NewTextButton_OutsideMenuLayout_IsCaught()
        {
            string v = Assert.Single(ClipLeakScanner.Scan("src/Gui/ModCard.cs", "var b = new GuiElementTextButton(api, \"x\", f, h, onClick, bounds);"));
            Assert.StartsWith("src/Gui/ModCard.cs:1:", v);
            Assert.Contains("GuiElementTextButton", v);
        }

        [Fact]
        public void RuleC_NewTextButton_InMenuLayout_OutsideClip_IsAllowed()
        {
            Assert.Empty(ClipLeakScanner.Scan(ClipLeakScanner.MenuLayoutPath, "var b = new GuiElementTextButton(api, \"x\", f, h, onClick, bounds);"));
        }

        [Fact]
        public void RuleC_NewTextButton_InMenuLayout_InsideClip_IsCaught()
        {
            const string code = "composer.BeginClip(clip);\nvar b = new GuiElementTextButton(api, \"x\", f, h, onClick, bounds);\ncomposer.EndClip();";

            string v = Assert.Single(ClipLeakScanner.Scan(ClipLeakScanner.MenuLayoutPath, code));
            Assert.StartsWith(ClipLeakScanner.MenuLayoutPath + ":2:", v);
        }

        // ---------------------------------------------------------------- rules a/b/c: every other way to create one

        /// <summary>
        /// Creation forms other than `new T(`, with T standing for the guarded type. The violation is
        /// always on line 3 (lines 1-2 are padding, any setup sits on the same line).
        /// </summary>
        private static readonly string[] CreationForms =
        {
            "\n\nT local = new(api, bounds);",                                          // local / field
            "\n\nT? nullable = new(api, bounds);",                                      // nullable local
            "\n\nVintagestory.API.Client.T qualified = new(api, bounds);",              // qualified type
            "\n\nglobal::Vintagestory.API.Client.T g = new (api, bounds);",             // global:: and a space
            "\n\nprivate readonly T field = new(api, bounds);",                         // field
            "\n\npublic T Prop { get; set; } = new(api, bounds);",                      // auto-property initializer
            "\n\npublic T Prop => new(api, bounds);",                                   // expression-bodied property
            "\n\npublic T Prop { get => new(api, bounds); }",                           // getter
            "\n\nstatic T Make(ICoreClientAPI api, ElementBounds b) => new(api, b);",   // expression-bodied method
            "static T Make(ICoreClientAPI api)\n{\n    int unused = 1; return new(api, bounds);\n}", // return in a method body
            "public T Prop\n{\n    get { return new(api, bounds); }\n}",               // return in a getter
            "void Make(out T made)\n{\n    made = new(api, bounds);\n}",               // out parameter
            "private T field;\npublic Screen()\n{ this.field = new(api, bounds); }",     // field set in a constructor
            "T later;\nif (a) later = null;\nelse later = new(api, bounds);",            // assigned after declaration, after `else`
            "\n\nvar made = new Vintagestory.API.Client.T(api, bounds);",               // qualified explicit new
            "\n\nobject made = Activator.CreateInstance(typeof(T), api, bounds);",
            "\n\nobject made = Activator.CreateInstance(typeof(Vintagestory.API.Client.T));",
            "\n\nvar made = Activator.CreateInstance<T>();",
            "\n\nobject made = AccessTools.CreateInstance(typeof(T));",
            "\n\nvar made = AccessTools.CreateInstance<T>();",
        };

        private static readonly string[] VanillaControls =
            { "GuiElementTextInput", "GuiElementNumberInput", "GuiElementSwitch", "GuiElementSlider", "GuiElementDropDown" };

        private static string Form(int form, string type) => Regex.Replace(CreationForms[form], @"\bT\b", type);

        public static IEnumerable<object[]> FormIndices() => Enumerable.Range(0, CreationForms.Length).Select(i => new object[] { i });

        [Theory]
        [MemberData(nameof(FormIndices))]
        public void RuleB_VanillaControl_AnyCreationForm_IsCaughtAnywhere(int form)
        {
            foreach (string type in VanillaControls)
            {
                foreach (string path in new[] { "src/Gui/SomeScreen.cs", ClipLeakScanner.ClippedListPath, ClipLeakScanner.MenuLayoutPath, "src/Gui/ClippedControls.cs" })
                {
                    List<string> found = ClipLeakScanner.Scan(path, Form(form, type));
                    string v = Assert.Single(found);
                    Assert.StartsWith(path + ":3:", v);
                    Assert.Contains(type, v);
                    Assert.Contains(ClipLeakScanner.Advice, v);
                }
            }
        }

        [Theory]
        [MemberData(nameof(FormIndices))]
        public void RuleA_Container_AnyCreationForm_IsCaughtOutsideClippedList_AllowedInIt(int form)
        {
            string code = Form(form, "GuiElementContainer");

            string v = Assert.Single(ClipLeakScanner.Scan("src/Gui/ConfigEditor.cs", code));
            Assert.StartsWith("src/Gui/ConfigEditor.cs:3:", v);
            Assert.Contains("GuiElementContainer", v);

            Assert.Empty(ClipLeakScanner.Scan(ClipLeakScanner.ClippedListPath, code));
        }

        [Theory]
        [MemberData(nameof(FormIndices))]
        public void RuleC_TextButton_AnyCreationForm_AllowedOnlyInMenuLayoutOutsideClip(int form)
        {
            string code = Form(form, "GuiElementTextButton");

            string v = Assert.Single(ClipLeakScanner.Scan("src/Gui/ModCard.cs", code));
            Assert.StartsWith("src/Gui/ModCard.cs:3:", v);
            Assert.Contains("GuiElementTextButton", v);

            Assert.Empty(ClipLeakScanner.Scan(ClipLeakScanner.MenuLayoutPath, code));

            // the same code inside a clip in MenuLayout.cs: one line further down
            string clipped = "composer.BeginClip(clip);\n" + code + "\ncomposer.EndClip();";
            string inClip = Assert.Single(ClipLeakScanner.Scan(ClipLeakScanner.MenuLayoutPath, clipped));
            Assert.StartsWith(ClipLeakScanner.MenuLayoutPath + ":4:", inClip);
            Assert.Contains("inside a BeginClip/EndClip region", inClip);
        }

        [Theory]
        [InlineData("GuiElementClippedTextInput input = new(api, b, f, font);")]
        [InlineData("GuiElementClippedSwitch? sw = new(api, t, b, 20);")]
        [InlineData("public GuiElementClippedNumberInput Num { get; } = new(api, b, t, f);")]
        [InlineData("static GuiElementClippedSlider Make() => new(api, v, b);")]
        [InlineData("static GuiElementClippedDropDown Make() { return new(api, v, n, 0, s, b, f, false); }")]
        [InlineData("void Make(out GuiElementClippedTextButton b) { b = new(api, \"x\", f, h, c, bounds); }")]
        [InlineData("object o = Activator.CreateInstance(typeof(GuiElementClippedSwitch));")]
        [InlineData("var o = AccessTools.CreateInstance<GuiElementClippedTextInput>();")]
        [InlineData("internal sealed class GuiElementClippedTextButton : GuiElementTextButton, IClipAwareElement\n{\n"
            + "    public GuiElementClippedTextButton(ICoreClientAPI api) : base(api, \"x\", f, h, null, b, EnumButtonStyle.Normal) { }\n}")]
        public void ClippedSubclasses_AreNotCaught(string code)
        {
            Assert.Empty(ClipLeakScanner.Scan("src/Gui/ClippedControls.cs", code));
            Assert.Empty(ClipLeakScanner.Scan("src/Gui/ConfigEditor.cs", code));
        }

        [Theory]
        [InlineData("List<GuiElementSwitch> list = new();")]
        [InlineData("Dictionary<string, GuiElementDropDown> map = new();")]
        [InlineData("GuiElementSwitch[] arr = new GuiElementSwitch[3];")]
        [InlineData("GuiElementTextInput input = composer.GetTextInput(\"k\");\nvoid F() { string input = new('x', 3); }")]
        [InlineData("GuiElementTextInput input = null;\ninput = composer.GetTextInput(\"k\");")]
        [InlineData("GuiElementSwitch Get() { return composer.GetSwitch(\"k\"); }\nstring Name() { return new('x', 2); }")]
        [InlineData("GuiElementTextInput input;\nother.input = new(api);")]
        [InlineData("object shell = Activator.CreateInstance(shellType);")]
        [InlineData("object o = Activator.CreateInstance(typeof(GuiElementRichtext));")]
        public void SimilarButHarmlessCode_IsNotCaught(string code)
        {
            Assert.Empty(ClipLeakScanner.Scan("src/Gui/SomeScreen.cs", code));
        }

        // ---------------------------------------------------------------- rule d: adds inside a clip

        public static IEnumerable<object[]> ForbiddenAdds() => ClipLeakScanner.ForbiddenInClip.Select(n => new object[] { n });

        [Theory]
        [MemberData(nameof(ForbiddenAdds))]
        public void RuleD_InteractiveAddInsideClip_IsCaught(string method)
        {
            string code = "composer\n    .AddInset(inset)\n    .BeginClip(clipBounds)\n    ." + method + "(a, b)\n    .EndClip();";

            string v = Assert.Single(ClipLeakScanner.Scan("src/Gui/SomeScreen.cs", code));
            Assert.StartsWith("src/Gui/SomeScreen.cs:4:", v);
            Assert.Contains(method, v);
            Assert.Contains(ClipLeakScanner.Advice, v);
        }

        [Theory]
        [MemberData(nameof(ForbiddenAdds))]
        public void RuleD_InteractiveAddOutsideClip_IsAllowed(string method)
        {
            string code = "composer." + method + "(a, b)\n    .BeginClip(clipBounds)\n    .AddRichtext(t, f, b)\n    .EndClip()\n    ." + method + "(c, d);";

            Assert.Empty(ClipLeakScanner.Scan("src/Gui/SomeScreen.cs", code));
        }

        [Fact]
        public void RuleD_InsideClippedList_IsAllowed()
        {
            Assert.Empty(ClipLeakScanner.Scan(ClipLeakScanner.ClippedListPath, "composer.BeginClip(clip).AddInteractiveElement(container, key).EndClip();"));
        }

        [Fact]
        public void RuleD_UnclosedClip_RunsToEndOfFile()
        {
            const string code = "composer.BeginClip(clip);\n\n\ncomposer.AddSwitch(onToggle, bounds, key);";

            string v = Assert.Single(ClipLeakScanner.Scan("src/Gui/SomeScreen.cs", code));
            Assert.StartsWith("src/Gui/SomeScreen.cs:4:", v);
        }

        [Fact]
        public void RuleD_StatementFormClip_IsCaught()
        {
            const string code = "composer.BeginClip(clip);\ncomposer.AddRichtext(t, f, b);\ncomposer.AddSmallButton(\"x\", onClick, b);\ncomposer.EndClip();";

            string v = Assert.Single(ClipLeakScanner.Scan("src/Gui/ModDbBrowserLayout.cs", code));
            Assert.StartsWith("src/Gui/ModDbBrowserLayout.cs:3:", v);
            Assert.Contains("AddSmallButton", v);
        }

        [Fact]
        public void RuleD_SimilarNames_AreNotCaught()
        {
            const string code = "composer.BeginClip(clip);\ncomposer.AddButtonRow(x);\nMyAddButton(y);\ncomposer.EndClip();";

            Assert.Empty(ClipLeakScanner.Scan("src/Gui/SomeScreen.cs", code));
        }

        // ---------------------------------------------------------------- texture rule: FreshTexture.Upload only

        [Theory]
        [InlineData("generateTexture(surface, ref texture);", "generateTexture")]
        [InlineData("api.Gui.LoadOrUpdateCairoTexture(surface, true, ref texture);", "LoadOrUpdateCairoTexture")]
        [InlineData("capi.Gui.LoadOrUpdateCairoTexture (surface, linearMag: true, ref tex);", "LoadOrUpdateCairoTexture")]
        [InlineData("this.generateTexture(surface, ref hoverTexture);", "generateTexture")]
        public void TextureRule_RawUpload_OutsideFreshTexture_IsCaught(string call, string method)
        {
            string code = "void Redraw()\n{\n    " + call + "\n}";

            string v = Assert.Single(ClipLeakScanner.Scan("src/Gui/GuiElementQueueCard.cs", code));
            Assert.StartsWith("src/Gui/GuiElementQueueCard.cs:3:", v);
            Assert.Contains(method, v);
            Assert.Contains("FreshTexture.Upload", v);
            Assert.Contains(ClipLeakScanner.TextureAdvice, v);

            // the rule applies in the other guard files too
            Assert.Single(ClipLeakScanner.Scan(ClipLeakScanner.ClippedListPath, code));
        }

        [Fact]
        public void TextureRule_RawUpload_InFreshTexture_IsAllowed()
        {
            const string code = "public static void Upload(ICoreClientAPI api, ImageSurface surface, ref LoadedTexture texture, bool linearMag = true)\n"
                + "{\n    api.Gui.LoadOrUpdateCairoTexture(surface, linearMag, ref fresh);\n    generateTexture(surface, ref fresh);\n}";

            Assert.Empty(ClipLeakScanner.Scan(ClipLeakScanner.FreshTexturePath, code));
            Assert.Empty(ClipLeakScanner.Scan("src\\Gui\\FreshTexture.cs", code));
        }

        [Theory]
        [InlineData("FreshTexture.Upload(api, surface, ref texture);")]
        [InlineData("// generateTexture(surface, ref texture) is what Komet breaks")]
        [InlineData("string s = \"LoadOrUpdateCairoTexture(\";")]
        [InlineData("regenerateTextures(); MyLoadOrUpdateCairoTextureHelper(x); generateTextureAtlas(y);")]
        public void TextureRule_SimilarButHarmlessCode_IsNotCaught(string code)
        {
            Assert.Empty(ClipLeakScanner.Scan("src/Gui/GuiElementQueueCard.cs", code));
        }

        // ---------------------------------------------------------------- compat rule: ModCompat only

        [Theory]
        [InlineData("bool on = api.ModLoader.IsModEnabled(\"komet\");", "IsModEnabled")]
        [InlineData("bool on = loader.IsModEnabled (modId);", "IsModEnabled")]
        [InlineData("if (IsModEnabled(\"komet\")) return;", "IsModEnabled")]
        [InlineData("var m = api.ModLoader.GetMod(\"komet\");", ".GetMod")]
        [InlineData("string v = loader.GetMod(id)?.Info?.Version;", ".GetMod")]
        [InlineData("var m = api.ModLoader . GetMod (\"komet\");", ".GetMod")]
        public void CompatRule_OtherModCheck_OutsideModCompat_IsCaught(string call, string what)
        {
            string code = "void Check()\n{\n    " + call + "\n}";

            string v = Assert.Single(ClipLeakScanner.Scan("src/Gui/FreshTexture.cs", code));
            Assert.StartsWith("src/Gui/FreshTexture.cs:3:", v);
            Assert.Contains("'" + what + "('", v);
            Assert.Contains("outside " + ClipLeakScanner.ModCompatPath, v);
            Assert.Contains("BetterMods.Compat.ModCompat", v);
            Assert.Contains(ClipLeakScanner.CompatAdvice, v);

            // the rule applies in the other Compat files and the guard files too
            Assert.Single(ClipLeakScanner.Scan("src/Compat/CompatWorkarounds.cs", code));
            Assert.Single(ClipLeakScanner.Scan(ClipLeakScanner.ClippedListPath, code));
        }

        [Fact]
        public void CompatRule_BothCallsOnOneLine_AreBothCaught()
        {
            const string code = "bool loaded = loader != null && loader.IsModEnabled(modId);\n"
                + "string version = loaded ? loader.GetMod(modId)?.Info?.Version : null;";

            List<string> found = ClipLeakScanner.Scan("src/BetterModsModSystem.cs", code);

            Assert.Equal(2, found.Count);
            Assert.StartsWith("src/BetterModsModSystem.cs:1:", found[0]);
            Assert.StartsWith("src/BetterModsModSystem.cs:2:", found[1]);
        }

        [Fact]
        public void CompatRule_InModCompat_IsAllowed()
        {
            const string code = "bool loaded = loader != null && loader.IsModEnabled(modId);\n"
                + "string version = loaded ? loader.GetMod(modId)?.Info?.Version : null;";

            Assert.Empty(ClipLeakScanner.Scan(ClipLeakScanner.ModCompatPath, code));
            Assert.Empty(ClipLeakScanner.Scan("src\\Compat\\ModCompat.cs", code));
            Assert.Empty(ClipLeakScanner.Scan("SRC/Compat/ModCompat.cs", code));
        }

        [Theory]
        [InlineData("if (ModCompat.IsActive(CompatWorkarounds.KometStaleTexture)) ModCompat.Used(w);")]
        [InlineData("var sys = api.ModLoader.GetModSystem<BetterModsModSystem>();")]
        [InlineData("var info = GetModInfo(path); var mods = loader.GetMods(); var x = loader.GetModById(id);")]
        [InlineData("bool on = MyIsModEnabledHelper(id) || IsModEnabledCached(id);")]
        [InlineData("// api.ModLoader.IsModEnabled(\"komet\") would bypass the gate")]
        [InlineData("/* loader.GetMod(id) */ string s = \"loader.IsModEnabled(x) .GetMod(y)\";")]
        [InlineData("string s = @\"IsModEnabled(\"\"komet\"\")\";")]
        public void CompatRule_SimilarButHarmlessCode_IsNotCaught(string code)
        {
            Assert.Empty(ClipLeakScanner.Scan("src/Gui/FreshTexture.cs", code));
        }

        // ---------------------------------------------------------------- comments and strings

        [Fact]
        public void CommentsAndStrings_AreIgnored()
        {
            const string code =
                "// var c = new GuiElementContainer(api, bounds);\n"
                + "/* new GuiElementTextInput(api, b) */\n"
                + "/// Must be called after <c>EndClip()</c>\n"
                + "string s = \"new GuiElementSlider(\";\n"
                + "string v = @\"new GuiElementSwitch(\"\" .BeginClip( \";\n"
                + "composer.BeginClip(clip) // .AddButton(x)\n"
                + "    .AddRichtext(\"AddButton(\", f, b)\n"
                + "    .EndClip();";

            Assert.Empty(ClipLeakScanner.Scan("src/Gui/SomeScreen.cs", code));
        }

        [Fact]
        public void EndClipInACommentInsideAClip_DoesNotEndTheRegion()
        {
            const string code = "composer.BeginClip(clip)\n    // see EndClip() below\n    .AddButton(x)\n    .EndClip();";

            string v = Assert.Single(ClipLeakScanner.Scan("src/Gui/SomeScreen.cs", code));
            Assert.StartsWith("src/Gui/SomeScreen.cs:3:", v);
        }

        [Fact]
        public void Blank_KeepsLengthAndLines()
        {
            const string code = "a // x\n\"q\\\"r\" /* y\nz */ b 'c' '\\''";

            string blanked = ClipLeakScanner.Blank(code);

            Assert.Equal(code.Length, blanked.Length);
            Assert.Equal(code.Count(ch => ch == '\n'), blanked.Count(ch => ch == '\n'));
            Assert.DoesNotContain("x", blanked);
            Assert.DoesNotContain("y", blanked);
            Assert.DoesNotContain("z", blanked);
            Assert.DoesNotContain("q", blanked);
            Assert.Contains("b", blanked);
        }
    }
}
