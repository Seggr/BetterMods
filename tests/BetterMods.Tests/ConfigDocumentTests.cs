using System.Linq;
using BetterMods.Config;
using Newtonsoft.Json.Linq;
using Xunit;

namespace BetterMods.Tests
{
    /// <summary><see cref="ConfigJson"/> (reading) and <see cref="ConfigDocument"/> (editing, writing).</summary>
    public class ConfigDocumentTests
    {
        // ---------------------------------------------------------------- helpers

        private static ConfigDocument ParseOk(string text)
        {
            ConfigDocument doc = ConfigDocument.Parse(text, out string error);
            Assert.True(doc != null, "expected a document, got: " + error);
            Assert.Null(error);
            return doc;
        }

        private static ConfigPath P(string text)
        {
            Assert.True(ConfigPath.TryParse(text, out ConfigPath path, out string error), error);
            return path;
        }

        private const string Typed = "{\"i\": 3, \"f\": 1.5, \"b\": true, \"s\": \"x\", \"arr\": [1, 2], \"o\": {\"k\": 1}, \"n\": null}";

        // ---------------------------------------------------------------- comments

        [Fact]
        public void Comments_BetweenObjectMembers_AreDroppedAndCounted()
        {
            ConfigDocument doc = ParseOk("{\n  \"a\": 1, /* block */\n  // line\n  \"b\": 2\n}");
            Assert.Equal(2, doc.CommentsInText);
            Assert.Equal(0, doc.CommentsKept);
            Assert.True(doc.CommentsDropped);
            Assert.Equal(new[] { "a", "b" }, doc.Root.Properties().Select(p => p.Name));
            Assert.DoesNotContain("block", doc.Serialize());
        }

        [Fact]
        public void Comments_BetweenKeyAndValue_AreDropped()
        {
            ConfigDocument doc = ParseOk("{\"a\": /* here */ 1}");
            Assert.Equal(1L, doc.Root["a"].Value<long>());
            Assert.True(doc.CommentsDropped);
        }

        [Fact]
        public void Comments_InArrays_AreKept()
        {
            ConfigDocument doc = ParseOk("{\"list\": [1, /* keep me */ 2]}");
            Assert.Equal(1, doc.CommentsInText);
            Assert.Equal(1, doc.CommentsKept);
            Assert.False(doc.CommentsDropped);
            Assert.Contains("keep me", doc.Serialize());

            ConfigDocument again = ParseOk(doc.Serialize());
            Assert.Equal(1, again.CommentsKept);
            Assert.Equal(2L, P("list[1]").Resolve(again.Root).Value<long>());
        }

        [Fact]
        public void Comments_LeadingAndTrailingRoot_DoNotBreakParsing()
        {
            ConfigDocument doc = ParseOk("// header\n/* licence */\n{\"a\": 1}\n// footer\n/* end */");
            Assert.Equal(1L, doc.Root["a"].Value<long>());
            Assert.Equal(4, doc.CommentsInText);
            Assert.Equal(0, doc.CommentsKept);
            Assert.True(doc.CommentsDropped);
        }

        [Fact]
        public void Comments_NoneInText_NothingDropped()
        {
            ConfigDocument doc = ParseOk("{\"a\": 1}");
            Assert.Equal(0, doc.CommentsInText);
            Assert.False(doc.CommentsDropped);
        }

        [Fact]
        public void ConfigJson_TryRead_DropCommentsMode_KeepsNone()
        {
            Assert.True(ConfigJson.TryRead("[1, /* c */ 2]", keepComments: false, out JToken token, out int inText, out int kept, out string error), error);
            Assert.Equal(1, inText);
            Assert.Equal(0, kept);
            Assert.Equal(2, ((JArray)token).Count);
        }

        // ---------------------------------------------------------------- errors

        [Theory]
        [InlineData("{\"a\": 1} x")]
        [InlineData("{\"a\": 1} {\"b\": 2}")]
        [InlineData("{\"a\": 1} // ok\n 5")]
        [InlineData("{\"a\": 1")]
        [InlineData("{\"a\": }")]
        [InlineData("[1, 2]")]
        [InlineData("42")]
        [InlineData("\"text\"")]
        [InlineData("null")]
        [InlineData("")]
        [InlineData("   \n ")]
        [InlineData(null)]
        [InlineData("/* only a comment */")]
        public void Parse_Refuses(string text)
        {
            ConfigDocument doc = ConfigDocument.Parse(text, out string error);
            Assert.Null(doc);
            Assert.False(string.IsNullOrEmpty(error));
        }

        [Fact]
        public void Parse_NonObjectRoot_SaysWhatItIs()
        {
            ConfigDocument.Parse("[1]", out string error);
            Assert.Contains("a list", error);
        }

        [Fact]
        public void ConfigJson_TryRead_AcceptsAnyRootValue()
        {
            Assert.True(ConfigJson.TryRead("/* c */ 42 // d", keepComments: true, out JToken token, out int inText, out _, out string error), error);
            Assert.Equal(42L, token.Value<long>());
            Assert.Equal(2, inText);
        }

        // ---------------------------------------------------------------- dates

        [Fact]
        public void DateStrings_SurviveARoundTripUnchanged()
        {
            const string text = "{\"d\": \"2024-01-01T10:00:00Z\", \"day\": \"2024-01-01\", \"local\": \"2024-06-30T23:59:59.1234567+02:00\"}";
            ConfigDocument doc = ParseOk(text);
            Assert.Equal(JTokenType.String, doc.Root["d"].Type);
            Assert.Equal(JTokenType.String, doc.Root["local"].Type);

            string written = doc.Serialize();
            Assert.Contains("\"2024-01-01T10:00:00Z\"", written);
            Assert.Contains("\"2024-01-01\"", written);
            Assert.Contains("\"2024-06-30T23:59:59.1234567+02:00\"", written);
        }

        // ---------------------------------------------------------------- TrySet keeps the type

        [Fact]
        public void TrySet_IntStaysInt()
        {
            ConfigDocument doc = ParseOk(Typed);
            Assert.True(doc.TrySet(P("i"), new JValue(7L), out string error), error);
            Assert.Equal(JTokenType.Integer, doc.Root["i"].Type);
            Assert.Equal(7L, doc.Root["i"].Value<long>());

            Assert.True(doc.TrySet(P("i"), new JValue(8.0), out error), error);
            Assert.Equal(JTokenType.Integer, doc.Root["i"].Type);
            Assert.Contains("\"i\": 8,", doc.Serialize());
        }

        [Fact]
        public void TrySet_IntRefusesAFraction()
        {
            ConfigDocument doc = ParseOk(Typed);
            string before = doc.Serialize();
            Assert.False(doc.TrySet(P("i"), new JValue(2.5), out string error));
            Assert.Contains("whole number", error);
            Assert.Equal(before, doc.Serialize());
        }

        [Fact]
        public void TrySet_FloatStaysFloat_AndFiveBecomesFivePointZero()
        {
            ConfigDocument doc = ParseOk(Typed);
            Assert.True(doc.TrySet(P("f"), new JValue(2.25), out string error), error);
            Assert.Equal(JTokenType.Float, doc.Root["f"].Type);
            Assert.Equal(2.25, doc.Root["f"].Value<double>());

            Assert.True(doc.TrySet(P("f"), new JValue(5L), out error), error);
            Assert.Equal(JTokenType.Float, doc.Root["f"].Type);
            Assert.Contains("\"f\": 5.0,", doc.Serialize());
        }

        [Fact]
        public void TrySet_SameTypeForOtherKinds()
        {
            ConfigDocument doc = ParseOk(Typed);
            Assert.True(doc.TrySet(P("b"), new JValue(false), out string error), error);
            Assert.True(doc.TrySet(P("s"), new JValue("y"), out error), error);
            Assert.True(doc.TrySet(P("arr"), new JArray(3, 4, 5), out error), error);
            Assert.True(doc.TrySet(P("o"), new JObject { ["z"] = 9 }, out error), error);
            Assert.True(doc.TrySet(P("arr[0]"), new JValue(30L), out error), error);

            Assert.False(doc.Root["b"].Value<bool>());
            Assert.Equal("y", doc.Root["s"].Value<string>());
            Assert.Equal(30L, doc.Root["arr"][0].Value<long>());
            Assert.Equal(9L, doc.Root["o"]["z"].Value<long>());
        }

        [Fact]
        public void TrySet_NullFieldAcceptsAnything()
        {
            ConfigDocument doc = ParseOk(Typed);
            Assert.True(doc.TrySet(P("n"), new JValue("now text"), out string error), error);
            Assert.Equal("now text", doc.Root["n"].Value<string>());
        }

        [Fact]
        public void TrySet_DoesNotAliasTheInput()
        {
            ConfigDocument doc = ParseOk(Typed);
            JArray input = new JArray(1);
            Assert.True(doc.TrySet(P("arr"), input, out _));
            input.Add(2);
            Assert.Single((JArray)doc.Root["arr"]);
        }

        [Theory]
        [InlineData("b", "\"true\"")]
        [InlineData("b", "1")]
        [InlineData("s", "5")]
        [InlineData("s", "true")]
        [InlineData("arr", "{}")]
        [InlineData("arr", "\"[1]\"")]
        [InlineData("o", "[]")]
        [InlineData("o", "null")]
        [InlineData("i", "\"5\"")]
        [InlineData("i", "true")]
        [InlineData("f", "\"1.5\"")]
        [InlineData("f", "[1.5]")]
        public void TrySet_TypeMismatch_FailsAndChangesNothing(string path, string valueJson)
        {
            ConfigDocument doc = ParseOk(Typed);
            string before = doc.Serialize();

            Assert.False(doc.TrySet(P(path), JToken.Parse(valueJson), out string error));
            Assert.False(string.IsNullOrEmpty(error));
            Assert.Equal(before, doc.Serialize());
        }

        [Fact]
        public void TrySet_MissingPathRootAndNull_Fail()
        {
            ConfigDocument doc = ParseOk(Typed);
            string before = doc.Serialize();

            Assert.False(doc.TrySet(P("missing"), new JValue(1L), out string error));
            Assert.Contains("not in the file", error);
            Assert.False(doc.TrySet(P("arr[5]"), new JValue(1L), out error));
            Assert.False(doc.TrySet(P("o.k.deeper"), new JValue(1L), out error));
            Assert.False(doc.TrySet(ConfigPath.Root, new JObject(), out error));
            Assert.False(doc.TrySet(null, new JValue(1L), out error));
            Assert.False(doc.TrySet(P("i"), null, out error));

            Assert.Equal(before, doc.Serialize());
            Assert.Null(doc.Root["missing"]);
        }

        [Fact]
        public void TrySet_CaseInsensitivePath_ReplacesTheFilesKey()
        {
            ConfigDocument doc = ParseOk("{\"MaxStack\": 64}");
            Assert.True(doc.TrySet(P("maxstack"), new JValue(32L), out string error), error);
            Assert.Equal(32L, doc.Root["MaxStack"].Value<long>());
            Assert.Null(doc.Root["maxstack"]);
            Assert.Single(doc.Root.Properties());
        }

        // ---------------------------------------------------------------- serialize

        [Fact]
        public void Serialize_KeepsUnknownKeysAndOrder()
        {
            ConfigDocument doc = ParseOk("{\"z\": 1, \"a\": {\"q\": 2, \"p\": 3}, \"m\": \"x\", \"unknownToTheEditor\": [true]}");
            Assert.True(doc.TrySet(P("a.p"), new JValue(4L), out string error), error);

            JObject written = JObject.Parse(doc.Serialize());
            Assert.Equal(new[] { "z", "a", "m", "unknownToTheEditor" }, written.Properties().Select(p => p.Name));
            Assert.Equal(new[] { "q", "p" }, ((JObject)written["a"]).Properties().Select(p => p.Name));
            Assert.Equal(4L, written["a"]["p"].Value<long>());
            Assert.True(written["unknownToTheEditor"][0].Value<bool>());
        }

        [Fact]
        public void Serialize_IsTwoSpaceIndented()
        {
            ConfigDocument doc = ParseOk("{\"a\":{\"b\":1}}");
            string expected = "{\n  \"a\": {\n    \"b\": 1\n  }\n}".Replace("\n", System.Environment.NewLine);
            Assert.Equal(expected, doc.Serialize());
        }

        [Fact]
        public void Get_ResolvesAndToleratesNull()
        {
            ConfigDocument doc = ParseOk(Typed);
            Assert.Equal(3L, doc.Get(P("i")).Value<long>());
            Assert.Null(doc.Get(P("nope")));
            Assert.Null(doc.Get(null));
        }

        [Fact]
        public void DuplicateKeys_LastWins()
        {
            ConfigDocument doc = ParseOk("{\"a\": 1, \"a\": 2}");
            Assert.Equal(2L, doc.Root["a"].Value<long>());
        }
    }
}
