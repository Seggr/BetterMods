using System;
using System.IO;
using BetterMods.Localization;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace BetterMods.Config
{
    /// <summary>
    /// The one way the config editor turns JSON text into a token. Pure.
    /// <para>
    /// Dates stay strings (<c>DateParseHandling.None</c>): Newtonsoft's default would turn
    /// <c>"2024-01-01"</c> into a Date token and write it back in a different format, changing a
    /// value nobody edited. Floats are doubles, so a float in the file stays a float.
    /// </para>
    /// <para>
    /// Comments, as the game's bundled Newtonsoft (13.0.4, verified by experiment) handles them
    /// with <c>CommentHandling.Load</c>: a comment between array items is kept as a Comment item; a
    /// comment between object members, between a key and its value, or before/after the root is
    /// <b>silently dropped</b> - a <c>JObject</c> cannot hold one. A leading comment would even
    /// become the "root" token, so leading and trailing comments are skipped here by hand.
    /// <see cref="TryRead"/> reports how many comments the text had and how many the tree kept, so
    /// a caller can tell the player that saving will lose some.
    /// </para>
    /// </summary>
    public static class ConfigJson
    {
        private static readonly JsonLoadSettings KeepComments = new JsonLoadSettings
        {
            CommentHandling = CommentHandling.Load,
            LineInfoHandling = LineInfoHandling.Ignore,
            DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Replace
        };

        private static readonly JsonLoadSettings DropComments = new JsonLoadSettings
        {
            CommentHandling = CommentHandling.Ignore,
            LineInfoHandling = LineInfoHandling.Ignore,
            DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Replace
        };

        /// <summary>
        /// Reads exactly one JSON value from <paramref name="text"/>. Comments around it are allowed;
        /// any other content after it is an error. Never throws.
        /// </summary>
        /// <param name="keepComments">Load comments the tree can hold (array items) instead of skipping all.</param>
        /// <param name="commentsInText">Every comment in the text.</param>
        /// <param name="commentsKept">Comment tokens that made it into the returned tree.</param>
        public static bool TryRead(string text, bool keepComments, out JToken token, out int commentsInText, out int commentsKept, out string error)
        {
            token = null;
            commentsInText = 0;
            commentsKept = 0;
            error = null;

            if (string.IsNullOrWhiteSpace(text))
            {
                error = Tr.T("the text is empty");
                return false;
            }

            try
            {
                commentsInText = CountComments(text);

                using (JsonTextReader reader = NewReader(text))
                {
                    if (!SkipComments(reader))
                    {
                        error = Tr.T("no JSON value found");
                        return false;
                    }

                    token = JToken.ReadFrom(reader, keepComments ? KeepComments : DropComments);

                    while (reader.Read())
                    {
                        if (reader.TokenType != JsonToken.Comment)
                        {
                            token = null;
                            error = Tr.T("unexpected content after the JSON value (line {0})", reader.LineNumber);
                            return false;
                        }
                    }
                }

                if (keepComments)
                {
                    foreach (JToken t in token.DescendantsAndSelfOrEmpty())
                    {
                        if (t.Type == JTokenType.Comment) commentsKept++;
                    }
                }

                return true;
            }
            catch (JsonException e)
            {
                token = null;
                error = e.Message;
                return false;
            }
            catch (Exception e)
            {
                token = null;
                error = e.GetType().Name + ": " + e.Message;
                return false;
            }
        }

        /// <summary>A JSON object, or null with an error. Never throws.</summary>
        public static JObject TryReadObject(string text, bool keepComments, out int commentsInText, out int commentsKept, out string error)
        {
            if (!TryRead(text, keepComments, out JToken token, out commentsInText, out commentsKept, out error)) return null;
            if (token is JObject obj) return obj;

            // tr: what a JSON file holds; {0} is "a list", "text", "a number"...
            error = Tr.T("the top level is {0}, not an object", Describe(token.Type));
            return null;
        }

        /// <summary>A short human name for a token type ("a number", "a list", ...). <c>true/false</c> and <c>null</c> are JSON words.</summary>
        public static string Describe(JTokenType type)
        {
            switch (type)
            {
                case JTokenType.Object: return Tr.T("an object"); // tr: a JSON object; fills "must be {0}, not {1}"
                case JTokenType.Array: return Tr.T("a list"); // tr: a kind of value; fills "must be {0}, not {1}"
                case JTokenType.Integer: return Tr.T("a whole number"); // tr: a kind of value; fills "must be {0}, not {1}"
                case JTokenType.Float: return Tr.T("a number"); // tr: a kind of value; fills "must be {0}, not {1}"
                case JTokenType.String: return Tr.T("text"); // tr: a kind of value; fills "must be {0}, not {1}"
                case JTokenType.Boolean: return "true/false";
                case JTokenType.Null: return "null";
                default: return type.ToString().ToLowerInvariant();
            }
        }

        private static JsonTextReader NewReader(string text)
        {
            return new JsonTextReader(new StringReader(text))
            {
                DateParseHandling = DateParseHandling.None,
                FloatParseHandling = FloatParseHandling.Double
            };
        }

        /// <summary>Advances to the first non-comment token. False at end of input.</summary>
        private static bool SkipComments(JsonTextReader reader)
        {
            while (reader.Read())
            {
                if (reader.TokenType != JsonToken.Comment) return true;
            }

            return false;
        }

        private static int CountComments(string text)
        {
            int count = 0;
            try
            {
                using (JsonTextReader reader = NewReader(text))
                {
                    while (reader.Read())
                    {
                        if (reader.TokenType == JsonToken.Comment) count++;
                    }
                }
            }
            catch (JsonException)
            {
                // The real read reports the error.
            }

            return count;
        }

        private static System.Collections.Generic.IEnumerable<JToken> DescendantsAndSelfOrEmpty(this JToken token)
        {
            if (token == null) yield break;
            yield return token;
            if (token is JContainer container)
            {
                foreach (JToken d in container.Descendants()) yield return d;
            }
        }
    }
}
