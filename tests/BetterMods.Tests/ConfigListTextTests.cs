using System.Globalization;
using System.Linq;
using System.Numerics;
using BetterMods.Config;
using Newtonsoft.Json.Linq;
using Xunit;

namespace BetterMods.Tests
{
    public class ConfigListTextTests
    {
        // ---------------------------------------------------------------- helpers

        private static JArray Parsed(string text, JTokenType elementType)
        {
            Assert.True(ConfigListText.TryParse(text, elementType, out JArray value, out string error), error);
            Assert.Null(error);
            Assert.NotNull(value);
            return value;
        }

        private static string Refused(string text, JTokenType elementType)
        {
            Assert.False(ConfigListText.TryParse(text, elementType, out JArray value, out string error));
            Assert.Null(value);
            Assert.False(string.IsNullOrEmpty(error));
            return error;
        }

        private static JToken J(string json) => json == null ? null : JToken.Parse(json);

        // ---------------------------------------------------------------- TryGetElementType

        [Theory]
        [InlineData("[\"hudui\", \"openhand\", \"esconfiggui\"]", JTokenType.String)]
        [InlineData("[\"a b\", \"x.y\"]", JTokenType.String)]   // inner spaces are fine
        [InlineData("[1, -2, 3]", JTokenType.Integer)]
        [InlineData("[0.5, 1.5]", JTokenType.Float)]
        [InlineData("[1, 2.5, 3]", JTokenType.Float)]        // whole numbers among fractions
        [InlineData("[2.5, 1]", JTokenType.Float)]
        [InlineData("[true, false]", JTokenType.Boolean)]
        public void TryGetElementType_OwnItems(string json, JTokenType expected)
        {
            Assert.True(ConfigListText.TryGetElementType(J(json), null, out JTokenType type));
            Assert.Equal(expected, type);
        }

        [Theory]
        [InlineData(null, JTokenType.String)]          // no hint: text
        [InlineData("[]", JTokenType.String)]          // an empty hint says nothing
        [InlineData("[1, 2]", JTokenType.Integer)]
        [InlineData("[1, 0.5]", JTokenType.Float)]
        [InlineData("[true]", JTokenType.Boolean)]
        [InlineData("[\"a\"]", JTokenType.String)]
        public void TryGetElementType_EmptyList_TakesTheHintsType(string hint, JTokenType expected)
        {
            Assert.True(ConfigListText.TryGetElementType(new JArray(), J(hint), out JTokenType type));
            Assert.Equal(expected, type);
        }

        [Fact]
        public void TryGetElementType_OwnItemsWinOverTheHint()
        {
            Assert.True(ConfigListText.TryGetElementType(new JArray("a"), new JArray(1), out JTokenType type));
            Assert.Equal(JTokenType.String, type);
        }

        [Theory]
        [InlineData("[\"a\", 1]")]            // mixed text and number
        [InlineData("[true, 1]")]             // mixed bool and number
        [InlineData("[\"a\", true]")]
        [InlineData("[null]")]
        [InlineData("[\"a\", null]")]
        [InlineData("[[1]]")]                 // nested list
        [InlineData("[{\"a\": 1}]")]          // object
        [InlineData("[\"a,b\"]")]             // a comma in an item
        [InlineData("[\"a\\nb\"]")]           // a line break
        [InlineData("[\"a\\rb\"]")]
        [InlineData("[\"\"]")]                // empty item
        [InlineData("[\" a\"]")]              // outer spaces
        [InlineData("[\"a \"]")]
        [InlineData("[\"a\", \" \"]")]
        public void TryGetElementType_Refuses(string json)
        {
            Assert.False(ConfigListText.TryGetElementType(J(json), null, out JTokenType type));
            Assert.Equal(JTokenType.None, type);
        }

        [Fact]
        public void TryGetElementType_RefusesACommentItem()
        {
            JArray list = new JArray(new JValue(1L), JValue.CreateComment(" note "), new JValue(2L));
            Assert.False(ConfigListText.TryGetElementType(list, null, out JTokenType type));
            Assert.Equal(JTokenType.None, type);
        }

        [Fact]
        public void TryGetElementType_RefusesABigInteger()
        {
            JArray list = new JArray(new JValue(1L), new JValue(BigInteger.Parse("100000000000000000000")));
            Assert.False(ConfigListText.TryGetElementType(list, null, out JTokenType type));
            Assert.Equal(JTokenType.None, type);
        }

        [Fact]
        public void TryGetElementType_RefusesANonFiniteFloat()
        {
            Assert.False(ConfigListText.TryGetElementType(new JArray(new JValue(double.NaN)), null, out _));
        }

        [Theory]
        [InlineData("\"x\"")]
        [InlineData("5")]
        [InlineData("{}")]
        [InlineData("null")]
        public void TryGetElementType_RefusesANonList(string json)
        {
            Assert.False(ConfigListText.TryGetElementType(J(json), null, out JTokenType type));
            Assert.Equal(JTokenType.None, type);
            Assert.False(ConfigListText.TryGetElementType(null, null, out type));
            Assert.Equal(JTokenType.None, type);
        }

        [Theory]
        [InlineData("\"a\"")]          // a hint that is not a list
        [InlineData("1")]
        [InlineData("{}")]
        [InlineData("null")]
        [InlineData("[\"a,b\"]")]      // a hint the text cannot represent
        [InlineData("[\"a\", 1]")]
        [InlineData("[[1]]")]
        public void TryGetElementType_RefusesABadHint(string hint)
        {
            Assert.False(ConfigListText.TryGetElementType(new JArray("x"), J(hint), out JTokenType type));
            Assert.Equal(JTokenType.None, type);
            Assert.False(ConfigListText.TryGetElementType(new JArray(), J(hint), out type));
            Assert.Equal(JTokenType.None, type);
        }

        // ---------------------------------------------------------------- Format

        [Theory]
        [InlineData("[\"hudui\",\"openhand\",\"esconfiggui\"]", "hudui, openhand, esconfiggui")]
        [InlineData("[\"a b\"]", "a b")]
        [InlineData("[1, -2, 300]", "1, -2, 300")]
        [InlineData("[0.5, 2.0, 1.25]", "0.5, 2, 1.25")]
        [InlineData("[1, 2.5]", "1, 2.5")]
        [InlineData("[true, false]", "true, false")]
        [InlineData("[]", "")]
        public void Format(string json, string expected)
        {
            Assert.Equal(expected, ConfigListText.Format(J(json)));
        }

        [Fact]
        public void Format_NullAndNonList()
        {
            Assert.Equal("", ConfigListText.Format(null));
            Assert.Equal("5", ConfigListText.Format(new JValue(5L)));
            Assert.Equal("\"x\"", ConfigListText.Format(new JValue("x")));
        }

        [Fact]
        public void Format_IgnoresTheCurrentCulture()
        {
            CultureInfo saved = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo("de-DE");
                Assert.Equal("0.5, 1234.5", ConfigListText.Format(new JArray(0.5, 1234.5)));
            }
            finally
            {
                CultureInfo.CurrentCulture = saved;
            }
        }

        // ---------------------------------------------------------------- TryParse

        [Fact]
        public void TryParse_TrimsAndDropsEmptyItems()
        {
            JArray value = Parsed("  a ,b,, ,c d ,", JTokenType.String);
            Assert.Equal(new[] { "a", "b", "c d" }, value.Select(v => (string)v));
            Assert.All(value, v => Assert.Equal(JTokenType.String, v.Type));
        }

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData(" , ,")]
        [InlineData(null)]
        public void TryParse_BlankIsAnEmptyList(string text)
        {
            Assert.Empty(Parsed(text, JTokenType.String));
            Assert.Empty(Parsed(text, JTokenType.Integer));
        }

        [Fact]
        public void TryParse_Integers()
        {
            JArray value = Parsed("1, -2, 2.0, 1e3", JTokenType.Integer);
            Assert.All(value, v => Assert.Equal(JTokenType.Integer, v.Type));
            Assert.Equal(new[] { 1L, -2L, 2L, 1000L }, value.Select(v => (long)v));
        }

        [Fact]
        public void TryParse_IntegerRefusesAFraction()
        {
            string error = Refused("1, 2.5, 3", JTokenType.Integer);
            Assert.Contains("2.5", error);
            Assert.Contains("not a whole number", error);
        }

        [Fact]
        public void TryParse_IntegerRefusesTooLarge()
        {
            string error = Refused("1e30", JTokenType.Integer);
            Assert.Contains("1e30", error);
            Assert.Contains("too large", error);
        }

        [Theory]
        [InlineData(JTokenType.Integer)]
        [InlineData(JTokenType.Float)]
        public void TryParse_NumberRefusesText(JTokenType elementType)
        {
            string error = Refused("1, abc", elementType);
            Assert.Contains("abc", error);
            Assert.Contains("not a number", error);
        }

        [Fact]
        public void TryParse_InvariantCulture_CommaSeparatesItems()
        {
            CultureInfo saved = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo("de-DE");
                JArray value = Parsed("1,5", JTokenType.Float);
                Assert.Equal(2, value.Count);
                Assert.Equal(new[] { 1L, 5L }, value.Select(v => (long)v));

                JArray dotted = Parsed("1.5", JTokenType.Float);
                Assert.Single(dotted);
                Assert.Equal(1.5, (double)dotted[0]);
            }
            finally
            {
                CultureInfo.CurrentCulture = saved;
            }
        }

        [Fact]
        public void TryParse_FloatKeepsAWholeNumberAsInteger()
        {
            JArray value = Parsed("2, 2.5, 1e2", JTokenType.Float);
            Assert.Equal(JTokenType.Integer, value[0].Type);
            Assert.Equal(2L, (long)value[0]);
            Assert.Equal(JTokenType.Float, value[1].Type);
            Assert.Equal(2.5, (double)value[1]);
            Assert.Equal(JTokenType.Float, value[2].Type); // an exponent is not "written as a whole number"
            Assert.Equal(100.0, (double)value[2]);
        }

        [Fact]
        public void TryParse_Booleans_IgnoreCase()
        {
            JArray value = Parsed("true, FALSE, True", JTokenType.Boolean);
            Assert.All(value, v => Assert.Equal(JTokenType.Boolean, v.Type));
            Assert.Equal(new[] { true, false, true }, value.Select(v => (bool)v));
        }

        [Theory]
        [InlineData("true, yes")]
        [InlineData("1")]
        [InlineData("tru")]
        public void TryParse_BadBoolean(string text)
        {
            string error = Refused(text, JTokenType.Boolean);
            Assert.Contains("is not true or false", error);
        }

        [Theory]
        [InlineData(JTokenType.Object)]
        [InlineData(JTokenType.Array)]
        [InlineData(JTokenType.Null)]
        [InlineData(JTokenType.None)]
        public void TryParse_UnsupportedElementType(JTokenType elementType)
        {
            Refused("a, b", elementType);
            Refused("", elementType);
        }

        [Theory]
        [InlineData("[\"hudui\",\"openhand\"]", JTokenType.String)]
        [InlineData("[1, -2]", JTokenType.Integer)]
        [InlineData("[0.5, 2, 1.25]", JTokenType.Float)]
        [InlineData("[true, false]", JTokenType.Boolean)]
        [InlineData("[]", JTokenType.String)]
        public void FormatThenParse_RoundTrips(string json, JTokenType elementType)
        {
            JToken original = J(json);
            Assert.True(ConfigListText.ListsEqual(original, Parsed(ConfigListText.Format(original), elementType)));
        }

        // ---------------------------------------------------------------- ListsEqual

        [Fact]
        public void ListsEqual()
        {
            Assert.True(ConfigListText.ListsEqual(J("[1]"), J("[1.0]")));
            Assert.True(ConfigListText.ListsEqual(J("[\"a\", \"b\"]"), J("[\"a\", \"b\"]")));
            Assert.True(ConfigListText.ListsEqual(J("[]"), J("[]")));
            Assert.False(ConfigListText.ListsEqual(J("[\"a\"]"), J("[\"a\", \"b\"]")));
            Assert.False(ConfigListText.ListsEqual(J("[\"a\", \"b\"]"), J("[\"b\", \"a\"]")));
            Assert.False(ConfigListText.ListsEqual(J("[1]"), J("[\"1\"]")));
            Assert.False(ConfigListText.ListsEqual(J("[true]"), J("[1]")));
        }

        [Fact]
        public void ListsEqual_NullsAndNonLists()
        {
            Assert.True(ConfigListText.ListsEqual(null, null));
            Assert.False(ConfigListText.ListsEqual(null, J("[]")));
            Assert.False(ConfigListText.ListsEqual(J("[]"), null));
            Assert.False(ConfigListText.ListsEqual(J("[1]"), J("1")));
            Assert.False(ConfigListText.ListsEqual(J("1"), J("1")));
        }
    }
}
