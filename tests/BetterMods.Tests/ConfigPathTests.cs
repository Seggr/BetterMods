using System.Linq;
using BetterMods.Config;
using Newtonsoft.Json.Linq;
using Xunit;

namespace BetterMods.Tests
{
    public class ConfigPathTests
    {
        // ---------------------------------------------------------------- helpers

        private static ConfigPath Ok(string text)
        {
            bool parsed = ConfigPath.TryParse(text, out ConfigPath path, out string error);
            Assert.True(parsed, "expected \"" + text + "\" to parse, got: " + error);
            Assert.Null(error);
            Assert.NotNull(path);
            return path;
        }

        private static void Fails(string text)
        {
            bool parsed = ConfigPath.TryParse(text, out ConfigPath path, out string error);
            Assert.False(parsed, "expected \"" + text + "\" to be refused");
            Assert.Null(path);
            Assert.False(string.IsNullOrEmpty(error));
        }

        /// <summary>Segments as "k:name" / "i:n", comma-joined.</summary>
        private static string Shape(ConfigPath path)
        {
            return string.Join(",", path.Segments.Select(s => s.IsIndex ? "i:" + s.Index : "k:" + s.Key));
        }

        private static JObject Doc(string json)
        {
            JObject root = ConfigJson.TryReadObject(json, keepComments: true, out _, out _, out string error);
            Assert.True(root != null, "test JSON did not parse: " + error);
            return root;
        }

        // ---------------------------------------------------------------- TryParse: accepted

        [Fact]
        public void TryParse_PlainDots_GiveKeys()
        {
            ConfigPath path = Ok("loot.rates.copper");
            Assert.Equal("k:loot,k:rates,k:copper", Shape(path));
            Assert.Equal(3, path.Count);
            Assert.False(path.IsRoot);
            Assert.Equal("copper", path.Last.Key);
        }

        [Fact]
        public void TryParse_BracketQuotedKeyWithDots_IsOneKey()
        {
            Assert.Equal("k:a.b,k:c", Shape(Ok("[\"a.b\"].c")));
            Assert.Equal("k:x,k:a.b", Shape(Ok("x[\"a.b\"]")));
        }

        [Fact]
        public void TryParse_Escapes_DoubleQuoteApostropheBackslash()
        {
            // Text: ["x\"y\'z\\w"]  ->  key: x"y'z\w
            ConfigPath path = Ok(@"[""x\""y\'z\\w""]");
            Assert.Single(path.Segments);
            Assert.Equal("x\"y'z\\w", path.Segments[0].Key);
        }

        [Fact]
        public void TryParse_SingleQuotes_WorkLikeDoubleQuotes()
        {
            Assert.Equal("k:a.b", Shape(Ok("['a.b']")));
            Assert.Equal("k:it's", Shape(Ok(@"['it\'s']")));
            Assert.Equal("k:say \"hi\"", Shape(Ok("['say \"hi\"']")));
        }

        [Fact]
        public void TryParse_Index_GivesIndexSegment()
        {
            ConfigPath path = Ok("drops[2].chance");
            Assert.Equal("k:drops,i:2,k:chance", Shape(path));
            Assert.True(path.Segments[1].IsIndex);
            Assert.Null(path.Segments[1].Key);
        }

        [Fact]
        public void TryParse_ChainedIndices()
        {
            Assert.Equal("k:m,i:0,i:1", Shape(Ok("m[0][1]")));
            Assert.Equal("i:0,i:1", Shape(Ok("[0][1]")));
            Assert.Equal("i:3,k:x", Shape(Ok("[3].x")));
        }

        [Fact]
        public void TryParse_DotBeforeBracket_IsAccepted()
        {
            Assert.Equal("k:a,i:0", Shape(Ok("a.[0]")));
            Assert.Equal(Ok("a[0]"), Ok("a.[0]"));
        }

        [Fact]
        public void TryParse_LargestIntIndex_IsAccepted()
        {
            Assert.Equal("k:a,i:2147483647", Shape(Ok("a[2147483647]")));
        }

        // ---------------------------------------------------------------- TryParse: refused

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("a..b")]
        [InlineData("a.")]
        [InlineData(".a")]
        [InlineData(".")]
        [InlineData("[x]")]
        [InlineData("[]")]
        [InlineData("[-1]")]
        [InlineData("[")]
        [InlineData("a[")]
        [InlineData("[0")]
        [InlineData("[\"a")]
        [InlineData("[\"a\"")]
        [InlineData("[\"a\"]x")]
        [InlineData("[0]x")]
        [InlineData("a]b")]
        [InlineData("a[0].")]
        [InlineData("a[2147483648]")]
        [InlineData("a[99999999999999999999]")]
        public void TryParse_Refuses(string text)
        {
            Fails(text);
        }

        // ---------------------------------------------------------------- ToString / IsPlainKey

        [Theory]
        [InlineData("loot.rates.copper", "loot.rates.copper")]
        [InlineData("drops[2].chance", "drops[2].chance")]
        [InlineData("a.[0]", "a[0]")]
        [InlineData("['a.b'].c", "[\"a.b\"].c")]
        [InlineData("[0][1]", "[0][1]")]
        public void ToString_IsCanonical(string input, string expected)
        {
            Assert.Equal(expected, Ok(input).ToString());
        }

        [Theory]
        [InlineData("loot.rates.copper")]
        [InlineData("drops[2].chance")]
        [InlineData("[\"a.b\"].c")]
        [InlineData(@"[""x\""y\'z\\w""]")]
        [InlineData("['it\\'s'][0]")]
        [InlineData("a[\"]\"].b[\"[\"]")]
        [InlineData("[0][1].x")]
        [InlineData("[\"\"]")]
        public void ToString_ReadsBackEqual(string input)
        {
            ConfigPath path = Ok(input);
            ConfigPath back = Ok(path.ToString());
            Assert.Equal(path, back);
            Assert.Equal(path.ToString(), back.ToString());
        }

        [Fact]
        public void ToString_BuiltPathWithAwkwardKeys_ReadsBackEqual()
        {
            ConfigPath path = ConfigPath.Root.Append("a\\b").Append("c\"d").Append(4).Append("e'f").Append("plain");
            ConfigPath back = Ok(path.ToString());
            Assert.Equal(path, back);
        }

        [Fact]
        public void ToString_Root_IsEmpty()
        {
            Assert.Equal("", ConfigPath.Root.ToString());
            Assert.True(ConfigPath.Root.IsRoot);
            Assert.Null(ConfigPath.Root.Last);
        }

        [Theory]
        [InlineData("abc", true)]
        [InlineData("a b", true)]
        [InlineData("a-b_c", true)]
        [InlineData("0", true)]
        [InlineData("", false)]
        [InlineData(null, false)]
        [InlineData("a.b", false)]
        [InlineData("a[", false)]
        [InlineData("a]", false)]
        [InlineData("a\"", false)]
        [InlineData("a'", false)]
        [InlineData("a\\", false)]
        public void IsPlainKey(string key, bool expected)
        {
            Assert.Equal(expected, ConfigPath.IsPlainKey(key));
        }

        // ---------------------------------------------------------------- Resolve

        [Fact]
        public void Resolve_ExactKeyBeatsCaseInsensitiveMatch()
        {
            JObject root = Doc("{\"Speed\": 1, \"speed\": 2}");
            Assert.Equal(2L, Ok("speed").Resolve(root).Value<long>());
            Assert.Equal(1L, Ok("Speed").Resolve(root).Value<long>());
        }

        [Fact]
        public void Resolve_FallsBackToCaseInsensitiveMatch()
        {
            JObject root = Doc("{\"Loot\": {\"MaxStack\": 64}}");
            Assert.Equal(64L, Ok("loot.maxstack").Resolve(root).Value<long>());
        }

        [Theory]
        [InlineData("missing")]
        [InlineData("a.missing")]
        [InlineData("list.key")]  // key on an array
        [InlineData("a[0]")]      // index on an object
        [InlineData("n.x")]       // key on a number
        [InlineData("n[0]")]      // index on a number
        [InlineData("list[3]")]   // past the end
        [InlineData("list[0].x")] // key on a number inside the list
        public void Resolve_MissingOrWrongKind_IsNull(string text)
        {
            JObject root = Doc("{\"a\": {\"b\": 1}, \"list\": [10, 20, 30], \"n\": 5}");
            Assert.Null(Ok(text).Resolve(root));
        }

        [Fact]
        public void Resolve_ArrayIndexSkipsComments()
        {
            JObject root = Doc("{\"list\": [ /* first */ 10, // second\n 20 /* third */ ]}");
            JArray list = (JArray)root["list"];
            Assert.Contains(list, t => t.Type == JTokenType.Comment);

            Assert.Equal(10L, Ok("list[0]").Resolve(root).Value<long>());
            Assert.Equal(20L, Ok("list[1]").Resolve(root).Value<long>());
            Assert.Null(Ok("list[2]").Resolve(root));
            Assert.Equal(20L, ConfigPath.ItemAt(list, 1).Value<long>());
            Assert.Null(ConfigPath.ItemAt(list, -1));
            Assert.Null(ConfigPath.ItemAt(null, 0));
        }

        [Fact]
        public void Resolve_PathStoppingAtArray_GivesTheWholeArray()
        {
            JObject root = Doc("{\"loot\": {\"drops\": [1, 2, 3]}}");
            JToken token = Ok("loot.drops").Resolve(root);
            Assert.IsType<JArray>(token);
            Assert.Same(root["loot"]["drops"], token);
        }

        [Fact]
        public void Resolve_NestedArrays()
        {
            JObject root = Doc("{\"m\": [[1, 2], [3, {\"x\": true}]]}");
            Assert.Equal(2L, Ok("m[0][1]").Resolve(root).Value<long>());
            Assert.True(Ok("m[1][1].x").Resolve(root).Value<bool>());
        }

        [Fact]
        public void Resolve_Root_IsTheRoot_AndNullRootIsNull()
        {
            JObject root = Doc("{\"a\": 1}");
            Assert.Same(root, ConfigPath.Root.Resolve(root));
            Assert.Null(Ok("a").Resolve(null));
        }

        // ---------------------------------------------------------------- FromToken

        [Fact]
        public void FromToken_UsesTheFilesCasing()
        {
            JObject root = Doc("{\"Outer\": {\"MaxStack\": 64}}");
            JToken token = Ok("outer.maxstack").Resolve(root);
            ConfigPath path = ConfigPath.FromToken(token, root);
            Assert.Equal("Outer.MaxStack", path.ToString());
        }

        [Fact]
        public void FromToken_IndicesSkipComments()
        {
            JObject root = Doc("{\"Outer\": {\"List\": [ /* c */ 5, /* d */ 6, {\"k\": 1}]}}");
            JArray list = (JArray)root["Outer"]["List"];
            JToken six = list.First(t => t.Type == JTokenType.Integer && t.Value<long>() == 6);

            Assert.Equal("Outer.List[1]", ConfigPath.FromToken(six, root).ToString());

            JToken k = Ok("outer.list[2].K").Resolve(root);
            ConfigPath kPath = ConfigPath.FromToken(k, root);
            Assert.Equal("Outer.List[2].k", kPath.ToString());
            Assert.Same(k, kPath.Resolve(root));
        }

        [Fact]
        public void FromToken_RootAndForeignTokens()
        {
            JObject root = Doc("{\"a\": 1}");
            JObject other = Doc("{\"a\": 1}");

            Assert.True(ConfigPath.FromToken(root, root).IsRoot);
            Assert.Null(ConfigPath.FromToken(other["a"], root));
            Assert.Null(ConfigPath.FromToken(null, root));
            Assert.Null(ConfigPath.FromToken(root["a"], null));
        }

        // ---------------------------------------------------------------- StartsWith / equality

        [Fact]
        public void StartsWith_AncestorsAndSelf()
        {
            ConfigPath path = Ok("a.b[0].c");
            Assert.True(path.StartsWith(ConfigPath.Root));
            Assert.True(path.StartsWith(Ok("a")));
            Assert.True(path.StartsWith(Ok("a.b")));
            Assert.True(path.StartsWith(Ok("a.b[0]")));
            Assert.True(path.StartsWith(Ok("a.b[0].c")));

            Assert.False(path.StartsWith(Ok("a.c")));
            Assert.False(path.StartsWith(Ok("a.b[1]")));
            Assert.False(path.StartsWith(Ok("a.b.0")));      // key "0" is not index 0
            Assert.False(path.StartsWith(Ok("A")));          // ordinal, like equality
            Assert.False(path.StartsWith(Ok("a.b[0].c.d"))); // longer
            Assert.False(path.StartsWith(null));
        }

        [Fact]
        public void Equality_AndHashCode()
        {
            ConfigPath a = Ok("a.b[2]");
            ConfigPath b = Ok("[\"a\"]['b'].[2]");
            Assert.True(a.Equals(b));
            Assert.True(a.Equals((object)b));
            Assert.Equal(a.GetHashCode(), b.GetHashCode());
            Assert.Equal(a, ConfigPath.Root.Append("a").Append("b").Append(2));

            Assert.NotEqual(Ok("a[0]"), Ok("a.0"));
            Assert.NotEqual(Ok("a.b"), Ok("a.B"));
            Assert.NotEqual(Ok("a.b"), Ok("a.b.c"));
            Assert.False(a.Equals(null));
            Assert.False(a.Equals("a.b[2]"));

            Assert.Equal(ConfigPath.Root, ConfigPath.FromSegments(null));
            Assert.Equal(ConfigPath.Root.GetHashCode(), ConfigPath.FromSegments(new ConfigPathSegment[0]).GetHashCode());
        }

        [Fact]
        public void Segment_Equality()
        {
            Assert.Equal(ConfigPathSegment.ForKey("x"), ConfigPathSegment.ForKey("x"));
            Assert.Equal(ConfigPathSegment.ForKey("x").GetHashCode(), ConfigPathSegment.ForKey("x").GetHashCode());
            Assert.Equal(ConfigPathSegment.ForIndex(3), ConfigPathSegment.ForIndex(3));
            Assert.NotEqual(ConfigPathSegment.ForIndex(3), ConfigPathSegment.ForIndex(4));
            Assert.NotEqual(ConfigPathSegment.ForKey("x"), ConfigPathSegment.ForKey("X"));
            Assert.NotEqual(ConfigPathSegment.ForKey("0"), ConfigPathSegment.ForIndex(0));
        }
    }
}
