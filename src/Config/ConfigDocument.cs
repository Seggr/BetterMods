using BetterMods.Localization;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace BetterMods.Config
{
    /// <summary>
    /// One mod config file held for editing: the parsed <see cref="JObject"/>, edited in place.
    /// <para>
    /// Pure (text in, text out; <see cref="ConfigFileIo"/> does the disk). Editing replaces a single
    /// value token, so keys the editor knows nothing about, key order and the comments the tree can
    /// hold all survive a save untouched. Every new value goes through
    /// <see cref="ConfigValueRules.TryCoerce"/> first, so it keeps the JSON type already in the file.
    /// </para>
    /// <para>
    /// <see cref="CommentsDropped"/> is the honest part: the game's Newtonsoft cannot keep a comment
    /// that sits between object members (see <see cref="ConfigJson"/>), so a hand-commented file
    /// loses those comments on save. The UI should say so before the first save of such a file.
    /// </para>
    /// </summary>
    public sealed class ConfigDocument
    {
        private ConfigDocument(JObject root, int commentsInText, int commentsKept)
        {
            Root = root;
            CommentsInText = commentsInText;
            CommentsKept = commentsKept;
        }

        public JObject Root { get; }

        /// <summary>Comments in the file as read.</summary>
        public int CommentsInText { get; }

        /// <summary>Comments the tree holds and will write back.</summary>
        public int CommentsKept { get; }

        /// <summary>True when saving will lose at least one comment the file had.</summary>
        public bool CommentsDropped => CommentsInText > CommentsKept;

        /// <summary>Parses file text. Null with an error for invalid JSON or a top level that is not an object. Never throws.</summary>
        public static ConfigDocument Parse(string text, out string error)
        {
            JObject root = ConfigJson.TryReadObject(text, keepComments: true, out int inText, out int kept, out error);
            return root == null ? null : new ConfigDocument(root, inText, kept);
        }

        /// <summary>The value at <paramref name="path"/>, or null.</summary>
        public JToken Get(ConfigPath path)
        {
            return path?.Resolve(Root);
        }

        /// <summary>
        /// Replaces the value at <paramref name="path"/> with <paramref name="value"/>, converted to
        /// the existing value's JSON type. Fails (and changes nothing) when the path does not resolve
        /// to an existing value, addresses the root, or the value cannot take that type. Slice 1 never
        /// adds keys: a setting the file does not have is not shown, so it is never written.
        /// </summary>
        public bool TrySet(ConfigPath path, JToken value, out string error)
        {
            error = null;

            if (path == null || path.IsRoot)
            {
                error = Tr.T("no setting path");
                return false;
            }

            JToken existing = path.Resolve(Root);
            if (existing == null)
            {
                error = Tr.T("\"{0}\" is not in the file", path); // tr: {0} is a setting name
                return false;
            }

            if (!ConfigValueRules.TryCoerce(existing, value, out JToken coerced, out error)) return false;

            existing.Replace(coerced);
            return true;
        }

        /// <summary>The document as indented JSON (two spaces, the layout the game's own <c>StoreModConfig</c> writes).</summary>
        public string Serialize()
        {
            return Root.ToString(Formatting.Indented);
        }
    }
}
