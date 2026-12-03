using System.Collections.Generic;
using System.Linq;
using BetterMods.Updates;
using Xunit;

namespace BetterMods.Tests
{
    /// <summary>
    /// The Phase 2 pure comment logic of the in-game mod DB browser:
    /// <see cref="ModBrowseRules.ParseComments"/>, <see cref="ModBrowseRules.OrderAndCap"/>,
    /// <see cref="ModBrowseRules.AuthorLabel"/>, <see cref="ModBrowseRules.FormatCommentVtml"/> and
    /// <see cref="ModBrowseRules.BuildCommentsVtml"/>.
    /// </summary>
    public class ModCommentRulesTests
    {
        private static ModComment Comment(
            int commentId = 0, int assetId = 0, int userId = 0,
            string body = null, string created = null, string lastModified = null)
        {
            return new ModComment
            {
                CommentId = commentId,
                AssetId = assetId,
                UserId = userId,
                BodyHtml = body,
                Created = created,
                LastModified = lastModified
            };
        }

        // The iteration-3 comment heading: a coloured, bold author name, then - when there is a
        // timestamp - a dimmer, smaller line with it. Mirrors ModBrowseRules.CommentHeading so the
        // expected strings stay readable.
        private static string Head(string who, string when = null) =>
            "<font color=\"#e8c37a\"><strong>" + who + "</strong></font>"
            + (string.IsNullOrEmpty(when) ? "" : "\n<font scale=\"85%\" opacity=\"0.55\">" + when + "</font>");

        // The dim rule BuildCommentsVtml puts between two entries (a leading newline, the rule, a blank line).
        private const string EntrySeparator = "\n<font opacity=\"0.25\">--------------------------------</font>\n\n";

        // ================================================================ ParseComments

        [Fact]
        public void ParseComments_WrapperForm_MapsEveryField()
        {
            string json = """
            {
              "statuscode": "200",
              "comments": [
                {
                  "commentid": 101,
                  "assetid": 83425,
                  "userid": 42,
                  "text": "<p>Great mod!</p>",
                  "created": "2026-12-01 10:00:00",
                  "lastmodified": "2026-12-01 10:05:00"
                }
              ]
            }
            """;

            List<ModComment> comments = ModBrowseRules.ParseComments(json);
            Assert.NotNull(comments);
            ModComment c = Assert.Single(comments);

            Assert.Equal(101, c.CommentId);
            Assert.Equal(83425, c.AssetId);
            Assert.Equal(42, c.UserId);
            Assert.Equal("<p>Great mod!</p>", c.BodyHtml);
            Assert.Equal("2026-12-01 10:00:00", c.Created);
            Assert.Equal("2026-12-01 10:05:00", c.LastModified);
        }

        [Fact]
        public void ParseComments_BareTopLevelArray_IsAccepted()
        {
            string json = """
            [
              { "commentid": 1, "userid": 5, "text": "a", "created": "2026-01-01 00:00:00" },
              { "commentid": 2, "userid": 6, "text": "b", "created": "2026-01-02 00:00:00" }
            ]
            """;

            List<ModComment> comments = ModBrowseRules.ParseComments(json);
            Assert.NotNull(comments);
            Assert.Equal(new[] { 1, 2 }, comments.Select(c => c.CommentId).ToArray());
        }

        [Fact]
        public void ParseComments_404_IsEmptyList_NotNull()
        {
            List<ModComment> comments = ModBrowseRules.ParseComments("""{ "statuscode": "404" }""");
            Assert.NotNull(comments);
            Assert.Empty(comments);
        }

        [Fact]
        public void ParseComments_MalformedOrNonJson_IsNull()
        {
            Assert.Null(ModBrowseRules.ParseComments(null));
            Assert.Null(ModBrowseRules.ParseComments("   "));
            Assert.Null(ModBrowseRules.ParseComments("not json"));
            // A JSON scalar is neither an object nor an array.
            Assert.Null(ModBrowseRules.ParseComments("42"));
            Assert.Null(ModBrowseRules.ParseComments("\"astring\""));
        }

        [Fact]
        public void ParseComments_StatusNot200Not404_IsNull()
        {
            Assert.Null(ModBrowseRules.ParseComments("""{ "statuscode": "500", "comments": [] }"""));
        }

        [Fact]
        public void ParseComments_ObjectWithoutCommentsArray_IsNull()
        {
            Assert.Null(ModBrowseRules.ParseComments("""{ "statuscode": "200" }"""));
            Assert.Null(ModBrowseRules.ParseComments("""{ "statuscode": "200", "comments": "notanarray" }"""));
        }

        [Fact]
        public void ParseComments_StatusAbsent_StillParses()
        {
            List<ModComment> comments = ModBrowseRules.ParseComments("""{ "comments": [ { "commentid": 9 } ] }""");
            Assert.NotNull(comments);
            Assert.Equal(9, Assert.Single(comments).CommentId);
        }

        [Fact]
        public void ParseComments_MissingFields_DefaultToZeroOrNull()
        {
            // An entry carrying nothing we read: ids default 0, strings default null.
            List<ModComment> comments = ModBrowseRules.ParseComments("""{ "statuscode": "200", "comments": [ {} ] }""");
            Assert.NotNull(comments);
            ModComment c = Assert.Single(comments);
            Assert.Equal(0, c.CommentId);
            Assert.Equal(0, c.AssetId);
            Assert.Equal(0, c.UserId);
            Assert.Null(c.BodyHtml);
            Assert.Null(c.Created);
            Assert.Null(c.LastModified);
        }

        [Fact]
        public void ParseComments_NonObjectEntries_AreSkipped()
        {
            string json = """
            {
              "statuscode": "200",
              "comments": [
                { "commentid": 1 },
                42,
                "a string",
                [ 1, 2 ],
                null,
                { "commentid": 2 }
              ]
            }
            """;
            List<ModComment> comments = ModBrowseRules.ParseComments(json);
            Assert.NotNull(comments);
            Assert.Equal(new[] { 1, 2 }, comments.Select(c => c.CommentId).ToArray());
        }

        [Fact]
        public void ParseComments_KeepsDbOrder()
        {
            string json = """
            {
              "statuscode": "200",
              "comments": [
                { "commentid": 3 },
                { "commentid": 1 },
                { "commentid": 2 }
              ]
            }
            """;
            // No reordering at parse time; OrderAndCap owns the ordering.
            Assert.Equal(new[] { 3, 1, 2 }, ModBrowseRules.ParseComments(json).Select(c => c.CommentId).ToArray());
        }

        // ================================================================ OrderAndCap

        private static int[] Ids(IEnumerable<ModComment> comments) => comments.Select(c => c.CommentId).ToArray();

        [Fact]
        public void OrderAndCap_NewestFirstByCreated()
        {
            List<ModComment> input = new List<ModComment>
            {
                Comment(commentId: 1, created: "2026-01-01 00:00:00"),
                Comment(commentId: 2, created: "2026-03-01 00:00:00"),
                Comment(commentId: 3, created: "2026-02-01 00:00:00")
            };
            Assert.Equal(new[] { 2, 3, 1 }, Ids(ModBrowseRules.OrderAndCap(input, 0)));
        }

        [Fact]
        public void OrderAndCap_CommentIdBreaksTies_HigherFirst()
        {
            List<ModComment> input = new List<ModComment>
            {
                Comment(commentId: 10, created: "2026-01-01 00:00:00"),
                Comment(commentId: 30, created: "2026-01-01 00:00:00"),
                Comment(commentId: 20, created: "2026-01-01 00:00:00")
            };
            Assert.Equal(new[] { 30, 20, 10 }, Ids(ModBrowseRules.OrderAndCap(input, 0)));
        }

        [Fact]
        public void OrderAndCap_UnreadableDatesSortOldest_SoLastNewestFirst()
        {
            List<ModComment> input = new List<ModComment>
            {
                Comment(commentId: 1, created: "garbage"),
                Comment(commentId: 2, created: "2026-05-05 00:00:00"),
                Comment(commentId: 3, created: null),
                Comment(commentId: 4, created: "2026-01-01 00:00:00")
            };
            // Readable dates newest-first (2 then 4), then the unreadable ones; among equally-unreadable
            // the higher commentid leads (3 before 1).
            Assert.Equal(new[] { 2, 4, 3, 1 }, Ids(ModBrowseRules.OrderAndCap(input, 0)));
        }

        [Fact]
        public void OrderAndCap_AppliesCap_KeepingTheNewest()
        {
            List<ModComment> input = new List<ModComment>
            {
                Comment(commentId: 1, created: "2026-01-01 00:00:00"),
                Comment(commentId: 2, created: "2026-02-01 00:00:00"),
                Comment(commentId: 3, created: "2026-03-01 00:00:00"),
                Comment(commentId: 4, created: "2026-04-01 00:00:00")
            };
            Assert.Equal(new[] { 4, 3 }, Ids(ModBrowseRules.OrderAndCap(input, 2)));
        }

        [Fact]
        public void OrderAndCap_NonPositiveCap_KeepsAll()
        {
            List<ModComment> input = new List<ModComment>
            {
                Comment(commentId: 1, created: "2026-01-01 00:00:00"),
                Comment(commentId: 2, created: "2026-02-01 00:00:00"),
                Comment(commentId: 3, created: "2026-03-01 00:00:00")
            };
            Assert.Equal(3, ModBrowseRules.OrderAndCap(input, 0).Count);
            Assert.Equal(3, ModBrowseRules.OrderAndCap(input, -5).Count);
        }

        [Fact]
        public void OrderAndCap_NullListAndNullEntries_AreSafe()
        {
            Assert.Empty(ModBrowseRules.OrderAndCap(null, 10));

            List<ModComment> input = new List<ModComment>
            {
                null,
                Comment(commentId: 1, created: "2026-01-01 00:00:00"),
                null,
                Comment(commentId: 2, created: "2026-02-01 00:00:00")
            };
            Assert.Equal(new[] { 2, 1 }, Ids(ModBrowseRules.OrderAndCap(input, 0)));
        }

        [Fact]
        public void OrderAndCap_StableForEqualKeys()
        {
            // Same created AND same commentid -> input order is preserved.
            List<ModComment> input = new List<ModComment>
            {
                Comment(commentId: 5, assetId: 1, created: "2026-01-01 00:00:00"),
                Comment(commentId: 5, assetId: 2, created: "2026-01-01 00:00:00"),
                Comment(commentId: 5, assetId: 3, created: "2026-01-01 00:00:00")
            };
            Assert.Equal(new[] { 1, 2, 3 }, ModBrowseRules.OrderAndCap(input, 0).Select(c => c.AssetId).ToArray());
        }

        // ================================================================ AuthorLabel

        [Fact]
        public void AuthorLabel_NonPositiveUserId_IsUnknownUser()
        {
            Assert.Equal("Unknown user", ModBrowseRules.AuthorLabel(0, null));
            Assert.Equal("Unknown user", ModBrowseRules.AuthorLabel(-3, new Dictionary<int, string> { [-3] = "Ignored" }));
        }

        [Fact]
        public void AuthorLabel_KnownNonBlankName_IsUsedAndTrimmed()
        {
            Dictionary<int, string> names = new Dictionary<int, string> { [42] = "  Maltiez  " };
            Assert.Equal("Maltiez", ModBrowseRules.AuthorLabel(42, names));
        }

        [Fact]
        public void AuthorLabel_BlankNameOrMissing_FallsBackToUserHash()
        {
            Assert.Equal("User #42", ModBrowseRules.AuthorLabel(42, new Dictionary<int, string> { [42] = "   " }));
            Assert.Equal("User #42", ModBrowseRules.AuthorLabel(42, new Dictionary<int, string> { [99] = "Someone" }));
        }

        [Fact]
        public void AuthorLabel_NullMap_IsSafe()
        {
            Assert.Equal("User #7", ModBrowseRules.AuthorLabel(7, null));
        }

        // ================================================================ FormatCommentVtml

        [Fact]
        public void FormatCommentVtml_HeadingHasAuthorAndDate_ThenBody()
        {
            ModComment c = Comment(body: "<p>Hello</p>", created: "2026-12-01 10:00:00");
            Assert.Equal(Head("Bob", "2026-12-01 10:00:00") + "\nHello",
                ModBrowseRules.FormatCommentVtml(c, "Bob"));
        }

        [Fact]
        public void FormatCommentVtml_NoDate_HeadingIsAuthorOnly()
        {
            ModComment c = Comment(body: "<p>Hello</p>", created: null);
            Assert.Equal(Head("Bob") + "\nHello", ModBrowseRules.FormatCommentVtml(c, "Bob"));
        }

        [Fact]
        public void FormatCommentVtml_EmptyBody_IsNoText()
        {
            Assert.Equal(Head("Bob") + "\n(no text)",
                ModBrowseRules.FormatCommentVtml(Comment(body: null, created: null), "Bob"));
            Assert.Equal(Head("Bob") + "\n(no text)",
                ModBrowseRules.FormatCommentVtml(Comment(body: "   ", created: null), "Bob"));
        }

        [Fact]
        public void FormatCommentVtml_NullComment_IsEmpty()
        {
            Assert.Equal("", ModBrowseRules.FormatCommentVtml(null, "Bob"));
        }

        [Fact]
        public void FormatCommentVtml_BlankAuthorLabel_BecomesUnknownUser()
        {
            Assert.Equal(Head("Unknown user") + "\n(no text)",
                ModBrowseRules.FormatCommentVtml(Comment(created: null), "   "));
        }

        [Fact]
        public void FormatCommentVtml_EscapesAngleBracketsInAuthorAndDate()
        {
            ModComment c = Comment(body: "<p>x</p>", created: "<when>");
            string vtml = ModBrowseRules.FormatCommentVtml(c, "<script>Bad</script>");
            // The author/date go through VtmlEscape: < and > become entities, so no live markup leaks.
            Assert.Equal(Head("&lt;script&gt;Bad&lt;/script&gt;", "&lt;when&gt;") + "\nx", vtml);
        }

        // ================================================================ BuildCommentsVtml

        [Fact]
        public void BuildCommentsVtml_EmptyOrNull_IsEmptyString()
        {
            Assert.Equal("", ModBrowseRules.BuildCommentsVtml(null, null, new HashSet<int>()));
            Assert.Equal("", ModBrowseRules.BuildCommentsVtml(new List<ModComment>(), null, new HashSet<int>()));
        }

        [Fact]
        public void BuildCommentsVtml_BlankLineBetweenEntries_AndResolvesAuthors()
        {
            List<ModComment> ordered = new List<ModComment>
            {
                Comment(commentId: 100, userId: 42, body: "<p>first</p>", created: "2026-02-01 00:00:00"),
                Comment(commentId: 0, userId: 0, body: "<p>second</p>", created: "2026-01-01 00:00:00")
            };
            // The author-name map is keyed by COMMENT id now (the mod page gives no userid).
            Dictionary<int, string> names = new Dictionary<int, string> { [100] = "Maltiez" };

            Assert.Equal(
                Head("Maltiez", "2026-02-01 00:00:00") + "\nfirst" +
                EntrySeparator +
                Head("Unknown user", "2026-01-01 00:00:00") + "\nsecond",
                ModBrowseRules.BuildCommentsVtml(ordered, names, new HashSet<int>()));
        }

        [Fact]
        public void BuildCommentsVtml_SkipsNullEntries_NoStrayBlankLines()
        {
            List<ModComment> ordered = new List<ModComment>
            {
                null,
                Comment(userId: 1, body: "<p>a</p>", created: null),
                null,
                Comment(userId: 2, body: "<p>b</p>", created: null),
                null
            };
            Assert.Equal(
                Head("User #1") + "\na" + EntrySeparator + Head("User #2") + "\nb",
                ModBrowseRules.BuildCommentsVtml(ordered, null, new HashSet<int>()));
        }

        [Fact]
        public void BuildCommentsVtml_ColoursAuthorName_AndDimsTimestampOnItsOwnLine()
        {
            string vtml = ModBrowseRules.BuildCommentsVtml(
                new List<ModComment> { Comment(commentId: 1, userId: 5, body: "<p>hi</p>", created: "2026-05-05 12:00:00") },
                new Dictionary<int, string> { [1] = "Alice" },
                new HashSet<int>());

            // The author name is drawn bold in the accent colour...
            Assert.Contains("<font color=\"#e8c37a\"><strong>Alice</strong></font>", vtml);
            // ...and the timestamp is a dim, smaller line of its own right after it.
            Assert.Contains("</font>\n<font scale=\"85%\" opacity=\"0.55\">2026-05-05 12:00:00</font>", vtml);
        }

        [Fact]
        public void BuildCommentsVtml_DimSeparatorBetweenComments_NotBeforeTheFirst()
        {
            const string sep = "<font opacity=\"0.25\">--------------------------------</font>";

            // One comment: no separator at all.
            string one = ModBrowseRules.BuildCommentsVtml(
                new List<ModComment> { Comment(commentId: 1, body: "a", created: null) }, null, new HashSet<int>());
            Assert.DoesNotContain(sep, one);

            // Three comments: exactly two separators, one between each adjacent pair.
            string many = ModBrowseRules.BuildCommentsVtml(
                new List<ModComment>
                {
                    Comment(commentId: 1, body: "a", created: null),
                    Comment(commentId: 2, body: "b", created: null),
                    Comment(commentId: 3, body: "c", created: null)
                }, null, new HashSet<int>());
            int separators = many.Split(new[] { sep }, System.StringSplitOptions.None).Length - 1;
            Assert.Equal(2, separators);
        }

        [Fact]
        public void BuildCommentsVtml_MoreLessToggles_WorkPerComment_WithTheExpandedIdSet()
        {
            // Two long (collapsible) comments; only #20 is in the expanded set.
            string vtml = ModBrowseRules.BuildCommentsVtml(
                new List<ModComment> { LongComment(10), LongComment(20) },
                null,
                new HashSet<int> { 20 });

            Assert.Contains("<a href=\"bettermods:comment:10\">[more]</a>", vtml); // 10 collapsed
            Assert.Contains("<a href=\"bettermods:comment:20\">[less]</a>", vtml); // 20 expanded
        }

        // ============================================== BuildCommentsVtml (collapse / expand toggles)

        // A body long enough (> previewLines of 2) to make a comment collapsible.
        private static ModComment LongComment(int commentId, int userId = 0) =>
            Comment(commentId: commentId, userId: userId, body: "line1<br>line2<br>line3<br>line4", created: null);

        [Fact]
        public void BuildCommentsVtml_CollapsedLongComment_EmitsMoreToggle()
        {
            string vtml = ModBrowseRules.BuildCommentsVtml(
                new List<ModComment> { LongComment(5) },
                new Dictionary<int, string> { [5] = "Alice" },
                new HashSet<int>());

            // Collapsed: a [more] link on the private comment scheme, keyed by the comment id.
            Assert.Contains("<a href=\"bettermods:comment:5\">[more]</a>", vtml);
            Assert.DoesNotContain("[less]", vtml);
            // Name resolved by COMMENT id.
            Assert.Contains("<strong>Alice</strong>", vtml);
            // Collapsed body shows only the preview (first two lines), not the tail.
            Assert.Contains("line1", vtml);
            Assert.DoesNotContain("line4", vtml);
        }

        [Fact]
        public void BuildCommentsVtml_ExpandedLongComment_EmitsLessToggle_AndWholeBody()
        {
            string vtml = ModBrowseRules.BuildCommentsVtml(
                new List<ModComment> { LongComment(5) },
                null,
                new HashSet<int> { 5 });

            Assert.Contains("<a href=\"bettermods:comment:5\">[less]</a>", vtml);
            Assert.DoesNotContain("[more]", vtml);
            Assert.Contains("line4", vtml); // the whole body, including the tail
        }

        [Fact]
        public void BuildCommentsVtml_ShortComment_HasNoToggle()
        {
            string vtml = ModBrowseRules.BuildCommentsVtml(
                new List<ModComment> { Comment(commentId: 6, body: "short", created: null) },
                null,
                new HashSet<int>());

            Assert.DoesNotContain("bettermods:comment", vtml);
        }

        [Fact]
        public void BuildCommentsVtml_ZeroCommentId_NeverGetsToggle_EvenWhenLong()
        {
            // commentid == 0 has no stable toggle target, so the body stays whole with no [more]/[less].
            string vtml = ModBrowseRules.BuildCommentsVtml(
                new List<ModComment> { LongComment(0) },
                null,
                new HashSet<int>());

            Assert.DoesNotContain("bettermods:comment", vtml);
            Assert.Contains("line4", vtml);
        }

        [Fact]
        public void BuildCommentsVtml_NameFallsBackToUserHash_WhenCommentIdAbsentFromMap()
        {
            string vtml = ModBrowseRules.BuildCommentsVtml(
                new List<ModComment> { Comment(commentId: 7, userId: 7, body: "x", created: null) },
                new Dictionary<int, string> { [999] = "Someone else" },
                new HashSet<int>());

            Assert.Contains("<strong>User #7</strong>", vtml);
        }

        // ============================================== comment-scheme hrefs (round-trip)

        [Fact]
        public void CommentToggleHref_RoundTrips()
        {
            Assert.Equal("bettermods:comment:5", ModBrowseRules.CommentToggleHref(5));

            Assert.True(ModBrowseRules.TryParseCommentToggleHref("bettermods:comment:5", out int id));
            Assert.Equal(5, id);
        }

        [Fact]
        public void PanelToggleHref_IsTheWholePanelScheme()
        {
            Assert.Equal("bettermods:comments", ModBrowseRules.PanelToggleHref);
            Assert.True(ModBrowseRules.IsPanelToggleHref("bettermods:comments"));
        }

        [Fact]
        public void PanelAndCommentSchemes_DoNotCrossMatch()
        {
            // The whole-panel scheme is not a per-comment toggle...
            Assert.False(ModBrowseRules.TryParseCommentToggleHref("bettermods:comments", out int _));
            // ...and a per-comment toggle is not the whole-panel scheme.
            Assert.False(ModBrowseRules.IsPanelToggleHref("bettermods:comment:5"));
        }

        [Fact]
        public void BothSchemes_RejectWebLinks()
        {
            Assert.False(ModBrowseRules.IsPanelToggleHref("https://mods.vintagestory.at/x"));
            Assert.False(ModBrowseRules.IsPanelToggleHref("http://example.com"));
            Assert.False(ModBrowseRules.TryParseCommentToggleHref("https://mods.vintagestory.at/x", out int _));
            Assert.False(ModBrowseRules.TryParseCommentToggleHref("http://example.com", out int _));
            // A zero/negative id is not a valid toggle.
            Assert.False(ModBrowseRules.TryParseCommentToggleHref("bettermods:comment:0", out int _));
            Assert.False(ModBrowseRules.TryParseCommentToggleHref("bettermods:comment:-3", out int _));
        }

        // ============================================== ParseCommentAuthors (mod-page scrape)

        // Verbatim from mods.vintagestory.at/carrycapacity (2026-12-03). 6104's body carries a non-author
        // link that must NOT be mistaken for the author.
        private const string CommentPageHtml = """
        <div class="comments threaded">
        	<div id="cmt-21275" class="editbox comment" data-order="0">
        	<div class="title"><span><a style="text-decoration:none;" href="#cmt-21275"><i class="bx bx-link-alt"></i></a>
        		<a href="/show/user/F7FB075CE6CD3A2C2649">RMasterGG</a>, <span title="Dec 27th 2023, 09:26:13">Dec 27th 2023 at 9:26 AM</span> </span></div>
        		<div class="body"><p>not working on 1.18.5</p></div>
        	</div><div id="cmt-6104" class="editbox comment" data-order="1">
        	<div class="title"><span><a style="text-decoration:none;" href="#cmt-6104"><i class="bx bx-link-alt"></i></a>
        		<a href="/show/user/FC36E675DF8E3027CBE9">NerdScurvy</a>, <span title="Oct 30th 2022, 03:41:11">Oct 30th 2022 at 3:41 AM</span> </span></div>
        		<div class="body"><p>I've started maintaining the mod under a new name <a href="https://mods.vintagestory.at/carryon">Carry On</a></p></div>
        	</div>
        </div>
        """;

        [Fact]
        public void ParseCommentAuthors_RealSample_KeysByCommentId_IgnoresBodyLinks()
        {
            Dictionary<int, string> map = ModBrowseRules.ParseCommentAuthors(CommentPageHtml);

            Assert.Equal(2, map.Count);
            Assert.Equal("RMasterGG", map[21275]);
            Assert.Equal("NerdScurvy", map[6104]);
        }

        [Fact]
        public void ParseCommentAuthors_MalformedOrEmpty_IsEmptyMap_NoThrow()
        {
            Assert.Empty(ModBrowseRules.ParseCommentAuthors(null));
            Assert.Empty(ModBrowseRules.ParseCommentAuthors(""));
            Assert.Empty(ModBrowseRules.ParseCommentAuthors("   "));
            Assert.Empty(ModBrowseRules.ParseCommentAuthors("<div>no comments here</div>"));
            // An id anchor with no author link in its block pairs to nothing.
            Assert.Empty(ModBrowseRules.ParseCommentAuthors("<div id=\"cmt-99\" class=\"comment\"><p>hi</p></div>"));
        }
    }
}
