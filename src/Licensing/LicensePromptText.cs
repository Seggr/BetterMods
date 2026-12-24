using System;
using System.Collections.Generic;
using System.Text;
using BetterMods.Gui;
using BetterMods.Localization;
using BetterMods.Updates;

namespace BetterMods.Licensing
{
    /// <summary>Why a license is being asked about, which decides what declining it means.</summary>
    public enum LicensePromptKind
    {
        /// <summary>Installing or updating it. Declined or closed: not installed.</summary>
        Install,

        /// <summary>Switching it on in a profile. Declined or closed: stays off.</summary>
        Enable,

        /// <summary>Choosing another installed version. Declined or closed: nothing changes.</summary>
        SelectVersion,

        /// <summary>Applying a profile that has it on. Declined: applied with it off. Closed: not applied.</summary>
        Profile,

        /// <summary>The game started with it on. Declined: switched off. Closed: nothing changes.</summary>
        StartUp,

        /// <summary>Starting a world with it on. Declined: switched off, the world starts. Closed: the world does not start.</summary>
        WorldStart,

        /// <summary>Joining a server with it. Declined or closed: no join.</summary>
        ServerJoin,

        /// <summary>It is already running in the open world. Declined or closed: the player is told how to stop using it.</summary>
        Loaded
    }

    /// <summary>The answer to one license prompt.</summary>
    public enum LicenseAnswer
    {
        /// <summary>Escape, Cancel, Not now, or something else took the window's place. Never recorded.</summary>
        Closed,

        Decline,

        Accept
    }

    /// <summary>One page of the license texts: the heading of its document and a piece of its text, both VTML.</summary>
    public sealed class LicensePage
    {
        /// <summary>For <see cref="Document"/>: what the prompt itself says, no text of the mod.</summary>
        public const int Details = -1;

        /// <summary>Which text it belongs to: 0 for the license, 1 for the agreement, or <see cref="Details"/>.</summary>
        public int Document;

        public string Heading;
        public string Body;
    }

    /// <summary>
    /// Everything a license prompt says, and how its texts are cut into pages. Mod names, types and license
    /// texts come from mod authors: all of them are shown as plain text, never as markup. Pure.
    /// </summary>
    public static class LicensePromptText
    {
        /// <summary>How many average characters fit on a line of the license text; a wide (CJK) character counts twice.</summary>
        public const int Columns = 76;

        /// <summary>Most lines on one page. The page scrolls; this only keeps it well below the largest texture the game can draw.</summary>
        public const int MaxLines = 120;

        // ---------------------------------------------------------------- the window

        /// <summary><paramref name="total"/> below two: just the title.</summary>
        public static string Title(int number, int total)
        {
            return total > 1
                ? Tr.T("Mod license ({0} of {1})", number, total) // tr: window title; the license of a mod; counts the licenses to answer
                : Tr.T("Mod license"); // tr: window title
        }

        /// <summary>Everything above the text: <see cref="NameVtml"/> and <see cref="DetailsVtml"/>.</summary>
        /// <param name="info">The license.</param>
        /// <param name="texts">Its texts as they are shown.</param>
        /// <param name="kind">Why it is asked about.</param>
        /// <param name="changed">The player accepted another license of this mod before.</param>
        /// <param name="dependents">The names of the mods that go off with it, or null.</param>
        public static string HeaderVtml(LicenseInfo info, LicenseTexts texts, LicensePromptKind kind, bool changed, IReadOnlyList<string> dependents = null)
        {
            return NameVtml(info) + "\n" + DetailsVtml(info, texts, kind, changed, dependents);
        }

        public static string NameVtml(LicenseInfo info) => "<strong>" + Line(NameOf(info), 90) + "</strong>";

        /// <summary>What kind of license, its texts when there are two, whether it changed, and what declining does.</summary>
        public static string DetailsVtml(LicenseInfo info, LicenseTexts texts, LicensePromptKind kind, bool changed, IReadOnlyList<string> dependents = null)
        {
            StringBuilder header = new StringBuilder();
            header.Append(Tr.T("License type: {0}", Line(info.Declaration.Type, 80)));
            if (changed) header.Append('\n').Append(Tr.T("The license of this mod has changed since you last accepted it."));
            if (texts.Agreement != null)
            {
                header.Append('\n').Append(Tr.T("You are asked to accept two texts: the license ({0}) and the end user license agreement ({1}).", // tr: two file names
                    Line(texts.License.File, 60), Line(texts.Agreement.File, 60)));
            }

            header.Append('\n').Append(DeclineMeans(kind));
            if (dependents?.Count > 0)
            {
                string mods = Line(Names(dependents, 10), 700);
                header.Append('\n').Append(kind == LicensePromptKind.Enable
                    ? Tr.T("These mods need it and stay switched off as well: {0}", mods) // tr: "it" is the mod whose license is declined
                    : Tr.T("Declining also switches off these mods, which need it: {0}", mods)); // tr: "it" is the mod whose license is declined
            }

            return header.ToString();
        }

        /// <summary>
        /// The pages where there is no room for the details above the text: a page of their own comes first, so
        /// that each text still starts at the top of its page.
        /// </summary>
        public static List<LicensePage> WithDetails(string details, List<LicensePage> pages)
        {
            List<LicensePage> all = new List<LicensePage> { new LicensePage { Document = LicensePage.Details, Heading = Title(1, 1), Body = details } };
            all.AddRange(pages);
            return all;
        }

        /// <summary>"Name 1.2.3", not escaped.</summary>
        public static string NameOf(LicenseInfo info)
        {
            string name = string.IsNullOrWhiteSpace(info.Name) ? info.ModId : info.Name;
            return string.IsNullOrEmpty(info.Version) ? name : name + " " + info.Version;
        }

        private static string DeclineMeans(LicensePromptKind kind)
        {
            switch (kind)
            {
                case LicensePromptKind.Install: return Tr.T("If you decline, it is not installed."); // tr: "it" is a mod
                case LicensePromptKind.Enable: return Tr.T("If you decline, it stays switched off."); // tr: "it" is a mod
                case LicensePromptKind.SelectVersion: return Tr.T("If you decline, the version is not changed."); // tr: of a mod
                case LicensePromptKind.Profile: return Tr.T("If you decline, the profile is applied with this mod switched off.");
                case LicensePromptKind.ServerJoin: return Tr.T("If you decline, you do not join the server.");
                case LicensePromptKind.Loaded: return Tr.T("It is running in this world. If you decline, leave the world to stop using it."); // tr: "it" is a mod
                default: return Tr.T("If you decline, it is switched off."); // tr: "it" is a mod
            }
        }

        /// <summary>The third button, or null where closing the window means the same as declining.</summary>
        public static string CloseLabel(LicensePromptKind kind)
        {
            switch (kind)
            {
                case LicensePromptKind.StartUp: return Tr.T("Not now");
                case LicensePromptKind.Profile:
                case LicensePromptKind.WorldStart: return Tr.T("Cancel");
                default: return null;
            }
        }

        /// <summary>The button that leads to one of the texts.</summary>
        public static string OpenLabel(int document)
        {
            return document == 0
                ? Tr.T("Show license") // tr: button: shows the license text of a mod
                : Tr.T("Show agreement"); // tr: button: shows the end user license agreement of a mod
        }

        /// <summary>Why Accept cannot be used yet, as VTML; empty when it can.</summary>
        /// <param name="unopened">The headings of the texts the player has not opened, VTML already.</param>
        public static string AcceptBlockedVtml(IReadOnlyList<string> unopened)
        {
            return unopened.Count == 0 ? "" : Tr.T("Accept is available once you have opened: {0}", string.Join(", ", unopened)); // tr: {0} is a text with its file name
        }

        // ---------------------------------------------------------------- the texts

        /// <summary>
        /// The license, then the end user agreement, each as it is shown and starting on a page of its own. Never empty.
        /// <paramref name="maxLines"/> is lowered on a large GUI scale. For <paramref name="breakLine"/> see <see cref="Split"/>.
        /// </summary>
        public static List<LicensePage> Pages(LicenseTexts texts, int columns = Columns, int maxLines = MaxLines, Func<string, List<string>> breakLine = null)
        {
            List<LicensePage> pages = new List<LicensePage>();
            Add(pages, 0, LicenseHeading(texts), texts.License.Text, columns, maxLines, breakLine);
            if (texts.Agreement != null) Add(pages, 1, AgreementHeading(texts), texts.Agreement.Text, columns, maxLines, breakLine);
            return pages;
        }

        public static string LicenseHeading(LicenseTexts texts)
        {
            return Tr.T("License ({0})", Line(texts.License.File, 80)); // tr: heading; {0} is a file name
        }

        public static string AgreementHeading(LicenseTexts texts)
        {
            return Tr.T("End user license agreement ({0})", Line(texts.Agreement.File, 80)); // tr: heading; {0} is a file name
        }

        private static void Add(List<LicensePage> pages, int document, string heading, string text, int columns, int maxLines, Func<string, List<string>> breakLine)
        {
            foreach (string page in Split(Shown(text), columns, maxLines, breakLine))
            {
                pages.Add(new LicensePage { Document = document, Heading = heading, Body = Escape(page) });
            }
        }

        /// <summary>
        /// The prompt's own VTML with breaks in the words that are too wide (<see cref="LongWordBreaks"/>): a
        /// sentence in Chinese is one word to the game. Only for text whose sole tags are a <c>strong</c> around a
        /// whole line.
        /// </summary>
        /// <param name="vtml">The text.</param>
        /// <param name="breakLine">The pieces of a line, as it is shown; the second argument is whether it is bold.</param>
        public static string BreakVtml(string vtml, Func<string, bool, List<string>> breakLine)
        {
            const string open = "<strong>";
            const string close = "</strong>";

            string[] lines = vtml.Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                bool bold = lines[i].StartsWith(open, StringComparison.Ordinal) && lines[i].EndsWith(close, StringComparison.Ordinal);
                string line = bold ? lines[i].Substring(open.Length, lines[i].Length - open.Length - close.Length) : lines[i];
                line = string.Join("\n", breakLine(line.Replace("&lt;", "<").Replace("&gt;", ">"), bold).ConvertAll(Escape));
                lines[i] = bold ? open + line + close : line;
            }

            return string.Join("\n", lines);
        }

        /// <summary>
        /// The text in pieces of at most <paramref name="maxLines"/> lines of <paramref name="columns"/>
        /// characters, cut at line ends - inside a line only when that line alone does not fit. Joined with
        /// <c>\n</c> where a line ended, the pieces are the text again.
        /// </summary>
        /// <param name="text">As it is shown.</param>
        /// <param name="columns">What a line holds, in average characters.</param>
        /// <param name="maxLines">The most lines of a page.</param>
        /// <param name="breakLine">
        /// The pieces that a line has to be shown in, because of a word that is too wide (<see cref="LongWordBreaks"/>).
        /// Each becomes a line of its own.
        /// </param>
        public static List<string> Split(string text, int columns, int maxLines, Func<string, List<string>> breakLine = null)
        {
            columns = Math.Max(10, columns);
            maxLines = Math.Max(1, maxLines);

            List<string> pages = new List<string>();
            StringBuilder page = new StringBuilder();
            int used = 0;

            void EndPage()
            {
                pages.Add(page.ToString());
                page.Clear();
                used = 0;
            }

            foreach ((string line, bool isOneLine) in Lines(text ?? "", breakLine))
            {
                string rest = line;
                int height = isOneLine ? 1 : Height(rest, columns);

                if (used > 0 && used + height > maxLines) EndPage();
                while (height > maxLines)
                {
                    int cut = ModUpdateRules.CutPoint(rest, FitLength(rest, columns * maxLines));
                    page.Append(rest, 0, cut);
                    EndPage();
                    rest = rest.Substring(cut);
                    height = Height(rest, columns);
                }

                if (used > 0) page.Append('\n');
                page.Append(rest);
                used += height;
            }

            if (used > 0 || pages.Count == 0) EndPage();
            return pages;
        }

        /// <summary>The lines, and for the pieces of a word that was too wide that they take one line, whatever the average says.</summary>
        private static IEnumerable<(string Line, bool IsOneLine)> Lines(string text, Func<string, List<string>> breakLine)
        {
            foreach (string line in text.Split('\n'))
            {
                List<string> pieces = breakLine?.Invoke(line);
                if (pieces == null || pieces.Count < 2)
                {
                    yield return (line, false);
                    continue;
                }

                foreach (string piece in pieces) yield return (piece, !piece.Contains(' '));
            }
        }

        private static int Height(string line, int columns)
        {
            int width = 0;
            foreach (char c in line) width += Width(c);
            return Math.Max(1, (width + columns - 1) / columns);
        }

        /// <summary>How many characters of <paramref name="line"/> fit into <paramref name="width"/>; at least one.</summary>
        private static int FitLength(string line, int width)
        {
            int length = 0;
            for (int used = 0; length < line.Length; length++)
            {
                used += Width(line[length]);
                if (used > width) break;
            }

            return Math.Max(1, length);
        }

        /// <summary>From the Hangul letters on (U+1100, and all of CJK) a character is about as wide as it is high.</summary>
        private static int Width(char c) => c >= 0x1100 && c <= 0x11FF || c >= 0x2E80 ? 2 : 1;

        /// <summary>
        /// Text from a mod with the characters the game can draw. Line breaks and spaces are kept.
        /// <see cref="Escape"/> comes last, after everything that measures or cuts the text.
        /// </summary>
        private static string Shown(string text) => ModUpdateRules.DisplayVtml((text ?? "").Replace("\t", "    "));

        /// <summary>
        /// Makes text VTML that shows it as it is: there is no tag in it, hence no link and no formatting. (VTML
        /// does not decode <c>&amp;amp;</c>, so a plain <c>&amp;</c> stays.)
        /// </summary>
        private static string Escape(string text) => text.Replace("<", "&lt;").Replace(">", "&gt;");

        private static string Line(string text, int maxLength)
        {
            return Escape(ModUpdateRules.DisplayLine(text, maxLength));
        }

        // ---------------------------------------------------------------- outcomes

        /// <summary>Why something was not installed, after "Could not install x: " and the like.</summary>
        public static string DeclinedReason => Tr.T("you did not accept its license"); // tr: why a mod was not installed or switched on

        public static string NotInstalled(string mods) => Tr.T("Not installed, because you did not accept the license: {0}", mods); // tr: {0} lists mods

        public static string SwitchedOff(string mods) => Tr.T("Switched off, because you declined the license: {0}", mods); // tr: {0} lists mods

        public static string AlsoSwitchedOff(string mods) => Tr.T("Also switched off, because they need it: {0}", mods); // tr: "they" are the mods in {0}, "it" the mod whose license was declined

        public static string NotApplied(string mods, string reason)
        {
            return Tr.T("The profile was not applied, because {0} could not be switched off in it: {1}", mods, reason); // tr: {0} lists mods, {1} the reason
        }

        public static string NotSwitchedOff(string mods, string reason)
        {
            return Tr.T("Could not switch off {0}: {1}. You declined the license, so switch it off on the Mods screen.", mods, reason); // tr: {0} lists mods, {1} the reason
        }

        public static string NotReloaded(string mods)
        {
            return Tr.T("The world was not reloaded, because you have not accepted the license of {0}. Leave to the main menu and start from there to be asked.", mods); // tr: {0} lists mods
        }

        public static string NotSaved(string reason)
        {
            return Tr.T("Your answer could not be saved ({0}), so you will be asked again the next time you start the game.", reason);
        }

        /// <summary>Several mods by name and version, on one line.</summary>
        public static string List(IReadOnlyList<LicenseInfo> mods)
        {
            List<string> names = new List<string>();
            foreach (LicenseInfo mod in mods) names.Add(NameOf(mod));
            return Names(names);
        }

        /// <summary>Several names on one line, with the number of those left out.</summary>
        public static string Names(IReadOnlyList<string> names, int shown = 3)
        {
            List<string> some = new List<string>();
            for (int i = 0; i < names.Count && i < shown; i++) some.Add(ModUpdateRules.DisplayLine(names[i], 60));

            string joined = string.Join(", ", some);
            int rest = names.Count - shown;
            return rest > 0 ? Tr.N(rest, "{1} and {0} more", "{1} and {0} more", joined) : joined; // tr: {1} is a list of mods
        }
    }
}
