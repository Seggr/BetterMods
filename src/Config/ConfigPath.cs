using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Newtonsoft.Json.Linq;

namespace BetterMods.Config
{
    /// <summary>One step of a <see cref="ConfigPath"/>: an object key, or an array index.</summary>
    public sealed class ConfigPathSegment : IEquatable<ConfigPathSegment>
    {
        private ConfigPathSegment(string key, int index)
        {
            Key = key;
            Index = index;
        }

        /// <summary>The object key, or null for an array index.</summary>
        public string Key { get; }

        /// <summary>The 0-based array index, or -1 for an object key.</summary>
        public int Index { get; }

        public bool IsIndex => Key == null;

        public static ConfigPathSegment ForKey(string key) => new ConfigPathSegment(key ?? "", -1);

        public static ConfigPathSegment ForIndex(int index) => new ConfigPathSegment(null, Math.Max(0, index));

        public bool Equals(ConfigPathSegment other)
        {
            return other != null && Index == other.Index && string.Equals(Key, other.Key, StringComparison.Ordinal);
        }

        public override bool Equals(object obj) => Equals(obj as ConfigPathSegment);

        public override int GetHashCode() => IsIndex ? Index : StringComparer.Ordinal.GetHashCode(Key);
    }

    /// <summary>
    /// The address of one value in a mod's JSON config, as a declaration writes it:
    /// dot-separated keys (<c>loot.rates.copper</c>), a key that contains dots or other special
    /// characters in brackets and quotes (<c>["a.b"].c</c>), and array elements as <c>[n]</c>
    /// (<c>drops[2].chance</c>). A path that stops at an array key addresses the whole array.
    /// <para>
    /// Pure: no game, no file system. <see cref="TryParse"/> never throws; bad text is an error
    /// message. <see cref="ToString"/> produces the canonical form, which <see cref="TryParse"/>
    /// reads back to an equal path.
    /// </para>
    /// <para>
    /// Resolution against a document (<see cref="Resolve"/>) tries each key case-sensitively first
    /// and then case-insensitively, because the game deserialises configs with Newtonsoft's default,
    /// case-insensitive property matching - a declaration that says <c>maxStack</c> describes the
    /// same setting as a file that says <c>MaxStack</c>. Array indices skip comment tokens, which a
    /// <c>JArray</c> loaded with <c>CommentHandling.Load</c> keeps as items.
    /// </para>
    /// </summary>
    public sealed class ConfigPath : IEquatable<ConfigPath>
    {
        private readonly ConfigPathSegment[] segments;

        private ConfigPath(ConfigPathSegment[] segments)
        {
            this.segments = segments;
        }

        /// <summary>The empty path: the document root. Never produced by <see cref="TryParse"/>.</summary>
        public static ConfigPath Root { get; } = new ConfigPath(Array.Empty<ConfigPathSegment>());

        public IReadOnlyList<ConfigPathSegment> Segments => segments;

        public int Count => segments.Length;

        public bool IsRoot => segments.Length == 0;

        /// <summary>The last segment, or null for <see cref="Root"/>.</summary>
        public ConfigPathSegment Last => segments.Length == 0 ? null : segments[segments.Length - 1];

        public static ConfigPath FromSegments(IEnumerable<ConfigPathSegment> segments)
        {
            List<ConfigPathSegment> list = new List<ConfigPathSegment>();
            if (segments != null)
            {
                foreach (ConfigPathSegment segment in segments)
                {
                    if (segment != null) list.Add(segment);
                }
            }

            return new ConfigPath(list.ToArray());
        }

        public ConfigPath Append(string key) => Append(ConfigPathSegment.ForKey(key));

        public ConfigPath Append(int index) => Append(ConfigPathSegment.ForIndex(index));

        public ConfigPath Append(ConfigPathSegment segment)
        {
            if (segment == null) return this;
            ConfigPathSegment[] next = new ConfigPathSegment[segments.Length + 1];
            Array.Copy(segments, next, segments.Length);
            next[segments.Length] = segment;
            return new ConfigPath(next);
        }

        /// <summary>True when <paramref name="prefix"/> is this path or one of its ancestors.</summary>
        public bool StartsWith(ConfigPath prefix)
        {
            if (prefix == null || prefix.segments.Length > segments.Length) return false;
            for (int i = 0; i < prefix.segments.Length; i++)
            {
                if (!segments[i].Equals(prefix.segments[i])) return false;
            }

            return true;
        }

        // ---------------------------------------------------------------- parsing

        /// <summary>
        /// Parses declaration path text. Returns false with a reason for an empty path, an empty
        /// key (<c>a..b</c>, a trailing dot), an unclosed bracket or quote, a bracket that holds
        /// neither a non-negative integer nor a quoted key, or anything after a closing bracket other
        /// than <c>.</c>, <c>[</c> or the end. Quoted keys accept <c>"</c> or <c>'</c> and the escapes
        /// <c>\"</c>, <c>\'</c> and <c>\\</c>. Never throws.
        /// </summary>
        public static bool TryParse(string text, out ConfigPath path, out string error)
        {
            path = null;
            error = null;

            if (string.IsNullOrEmpty(text))
            {
                error = "the path is empty";
                return false;
            }

            List<ConfigPathSegment> result = new List<ConfigPathSegment>();
            int i = 0;
            bool expectKey = true; // at the start, or right after a '.'

            while (i < text.Length)
            {
                char c = text[i];

                if (c == '[')
                {
                    if (!TryReadBracket(text, ref i, out ConfigPathSegment segment, out error)) return false;
                    result.Add(segment);
                    expectKey = false;

                    if (i < text.Length && text[i] != '.' && text[i] != '[')
                    {
                        error = "unexpected '" + text[i] + "' after ']' at position " + i;
                        return false;
                    }

                    if (i < text.Length && text[i] == '.')
                    {
                        i++;
                        expectKey = true;
                        if (i == text.Length)
                        {
                            error = "the path ends with '.'";
                            return false;
                        }
                    }

                    continue;
                }

                if (!expectKey)
                {
                    // Unreachable through the loop above, kept as a guard.
                    error = "expected '.' or '[' at position " + i;
                    return false;
                }

                int start = i;
                while (i < text.Length && text[i] != '.' && text[i] != '[')
                {
                    if (text[i] == ']')
                    {
                        error = "unexpected ']' at position " + i;
                        return false;
                    }

                    i++;
                }

                if (i == start)
                {
                    error = "empty key at position " + start;
                    return false;
                }

                result.Add(ConfigPathSegment.ForKey(text.Substring(start, i - start)));
                expectKey = false;

                if (i < text.Length && text[i] == '.')
                {
                    i++;
                    expectKey = true;
                    if (i == text.Length)
                    {
                        error = "the path ends with '.'";
                        return false;
                    }
                }
            }

            path = new ConfigPath(result.ToArray());
            return true;
        }

        private static bool TryReadBracket(string text, ref int i, out ConfigPathSegment segment, out string error)
        {
            segment = null;
            error = null;
            int open = i;
            i++; // past '['

            if (i >= text.Length)
            {
                error = "unclosed '[' at position " + open;
                return false;
            }

            char c = text[i];
            if (c == '"' || c == '\'')
            {
                char quote = c;
                i++;
                StringBuilder key = new StringBuilder();
                bool closed = false;

                while (i < text.Length)
                {
                    char k = text[i];
                    if (k == '\\' && i + 1 < text.Length && (text[i + 1] == quote || text[i + 1] == '\\' || text[i + 1] == '"' || text[i + 1] == '\''))
                    {
                        key.Append(text[i + 1]);
                        i += 2;
                        continue;
                    }

                    if (k == quote)
                    {
                        closed = true;
                        i++;
                        break;
                    }

                    key.Append(k);
                    i++;
                }

                if (!closed)
                {
                    error = "unclosed quote in '[' at position " + open;
                    return false;
                }

                if (i >= text.Length || text[i] != ']')
                {
                    error = "expected ']' after the quoted key at position " + i;
                    return false;
                }

                i++; // past ']'
                segment = ConfigPathSegment.ForKey(key.ToString());
                return true;
            }

            int digitsStart = i;
            while (i < text.Length && text[i] >= '0' && text[i] <= '9') i++;

            if (i == digitsStart || i >= text.Length || text[i] != ']')
            {
                error = "'[' at position " + open + " must hold an index like [0] or a quoted key like [\"a.b\"]";
                return false;
            }

            if (!int.TryParse(text.Substring(digitsStart, i - digitsStart), NumberStyles.None, CultureInfo.InvariantCulture, out int index))
            {
                error = "index too large at position " + digitsStart;
                return false;
            }

            i++; // past ']'
            segment = ConfigPathSegment.ForIndex(index);
            return true;
        }

        // ---------------------------------------------------------------- formatting

        /// <summary>
        /// The canonical text: plain keys dotted, keys that need it bracketed and double-quoted,
        /// indices as <c>[n]</c>. Empty for <see cref="Root"/>.
        /// </summary>
        public override string ToString()
        {
            StringBuilder sb = new StringBuilder();
            foreach (ConfigPathSegment segment in segments)
            {
                if (segment.IsIndex)
                {
                    sb.Append('[').Append(segment.Index.ToString(CultureInfo.InvariantCulture)).Append(']');
                }
                else if (IsPlainKey(segment.Key))
                {
                    if (sb.Length > 0) sb.Append('.');
                    sb.Append(segment.Key);
                }
                else
                {
                    sb.Append("[\"").Append(segment.Key.Replace("\\", "\\\\").Replace("\"", "\\\"")).Append("\"]");
                }
            }

            return sb.ToString();
        }

        /// <summary>A key that can be written bare: non-empty, none of <c>. [ ] " '</c>, no backslash.</summary>
        public static bool IsPlainKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return false;
            foreach (char c in key)
            {
                if (c == '.' || c == '[' || c == ']' || c == '"' || c == '\'' || c == '\\') return false;
            }

            return true;
        }

        // ---------------------------------------------------------------- resolving

        /// <summary>
        /// The token this path addresses under <paramref name="root"/>, or null when any step is
        /// missing or of the wrong kind (a key on an array, an index on an object or past the end).
        /// <see cref="Root"/> resolves to <paramref name="root"/> itself. Never throws.
        /// </summary>
        public JToken Resolve(JToken root)
        {
            JToken current = root;
            foreach (ConfigPathSegment segment in segments)
            {
                current = Step(current, segment);
                if (current == null) return null;
            }

            return current;
        }

        private static JToken Step(JToken current, ConfigPathSegment segment)
        {
            if (segment.IsIndex)
            {
                return current is JArray array ? ItemAt(array, segment.Index) : null;
            }

            if (current is not JObject obj) return null;

            JProperty exact = obj.Property(segment.Key, StringComparison.Ordinal);
            if (exact != null) return exact.Value;

            return obj.Property(segment.Key, StringComparison.OrdinalIgnoreCase)?.Value;
        }

        /// <summary>The <paramref name="index"/>-th array item that is not a comment, or null.</summary>
        public static JToken ItemAt(JArray array, int index)
        {
            if (array == null || index < 0) return null;

            int seen = 0;
            foreach (JToken item in array)
            {
                if (item.Type == JTokenType.Comment) continue;
                if (seen == index) return item;
                seen++;
            }

            return null;
        }

        /// <summary>
        /// The path of <paramref name="token"/> relative to <paramref name="root"/>, with keys spelled
        /// as they are in the document (so a case-insensitive match comes back with the file's
        /// casing). Null when <paramref name="token"/> is not under <paramref name="root"/>.
        /// </summary>
        public static ConfigPath FromToken(JToken token, JToken root)
        {
            if (token == null || root == null) return null;

            List<ConfigPathSegment> reversed = new List<ConfigPathSegment>();
            JToken current = token;

            while (!ReferenceEquals(current, root))
            {
                JContainer parent = current.Parent;
                if (parent == null) return null;

                if (parent is JProperty property)
                {
                    reversed.Add(ConfigPathSegment.ForKey(property.Name));
                    current = property.Parent;
                    if (current == null) return null;
                }
                else if (parent is JArray array)
                {
                    int index = 0;
                    bool found = false;
                    foreach (JToken item in array)
                    {
                        if (ReferenceEquals(item, current))
                        {
                            found = true;
                            break;
                        }

                        if (item.Type != JTokenType.Comment) index++;
                    }

                    if (!found) return null;
                    reversed.Add(ConfigPathSegment.ForIndex(index));
                    current = array;
                }
                else
                {
                    return null;
                }
            }

            reversed.Reverse();
            return new ConfigPath(reversed.ToArray());
        }

        // ---------------------------------------------------------------- equality

        public bool Equals(ConfigPath other)
        {
            if (other == null || other.segments.Length != segments.Length) return false;
            for (int i = 0; i < segments.Length; i++)
            {
                if (!segments[i].Equals(other.segments[i])) return false;
            }

            return true;
        }

        public override bool Equals(object obj) => Equals(obj as ConfigPath);

        public override int GetHashCode()
        {
            int hash = 17;
            foreach (ConfigPathSegment segment in segments) hash = unchecked(hash * 31 + segment.GetHashCode());
            return hash;
        }
    }
}
