using System;
using System.Collections.Generic;
using System.Linq;
using BetterMods.Updates;
using Xunit;

namespace BetterMods.Tests
{
    public class SelfUpdateRulesTests
    {
        // ---------------------------------------------------------------- game requirement

        private static KeyValuePair<string, string> Dep(string id, string version) => new KeyValuePair<string, string>(id, version);

        /// <summary>
        /// Stands in for DependencyRules.Satisfies, which needs the game's ProperVersion.dll: numeric
        /// versions only, "" and "*" always pass.
        /// </summary>
        private static bool Satisfies(string required, string provided)
        {
            return string.IsNullOrEmpty(required) || required == "*" || Version.Parse(provided) >= Version.Parse(required);
        }

        private static string Problem(params KeyValuePair<string, string>[] dependencies)
        {
            return SelfUpdateRules.GameRequirementProblem(dependencies, "1.22.7", Satisfies);
        }

        [Theory]
        [InlineData("1.22.8")]
        [InlineData("1.23.0")]
        public void GameRequirement_NotMet_IsRefused_NamingBothVersions(string required)
        {
            string problem = Problem(Dep("game", required));

            Assert.NotNull(problem);
            Assert.Contains(required, problem);
            Assert.Contains("1.22.7", problem);
        }

        [Theory]
        [InlineData("1.22.7")]
        [InlineData("1.22.0")]
        [InlineData("*")]
        [InlineData("")]
        [InlineData(null)]
        public void GameRequirement_Met_IsAccepted(string required)
        {
            Assert.Null(Problem(Dep("game", required)));
        }

        [Fact]
        public void GameRequirement_NoneDeclared_IsAccepted()
        {
            Assert.Null(Problem());
            Assert.Null(SelfUpdateRules.GameRequirementProblem(null, "1.22.7", Satisfies));
        }

        [Fact]
        public void GameRequirement_OnlyGameCounts()
        {
            Assert.Null(Problem(Dep("othermod", "99.0.0"), Dep("gamex", "99.0.0"), Dep(null, "99.0.0"), Dep("game", "1.22.0")));
        }

        [Theory]
        [InlineData("Game")]
        [InlineData(" game ")]
        public void GameRequirement_IdCaseAndPaddingDoNotHideIt(string id)
        {
            Assert.NotNull(Problem(Dep(id, "1.23.0")));
        }

        [Fact]
        public void GameRequirement_AnyUnmetEntryRefuses()
        {
            Assert.NotNull(Problem(Dep("othermod", "1.0.0"), Dep("game", "1.22.0"), Dep("game", "1.23.0")));
            Assert.NotNull(Problem(Dep("game", "1.23.0"), Dep("game", "1.22.0")));
        }

        // ---------------------------------------------------------------- notice

        [Fact]
        public void Notice_FullTextDiffersForUpdateRollbackMenuAndWorld()
        {
            string[] texts =
            {
                SelfUpdateRules.Notice(true, false).Full,
                SelfUpdateRules.Notice(true, true).Full,
                SelfUpdateRules.Notice(false, false).Full,
                SelfUpdateRules.Notice(false, true).Full
            };

            Assert.Equal(4, texts.Distinct().Count());
            Assert.All(texts, t => Assert.Contains("restart", t, StringComparison.OrdinalIgnoreCase));
        }

        [Fact]
        public void Notice_ARollbackIsNeverCalledAnUpdate()
        {
            foreach (bool inWorld in new[] { false, true })
            {
                SelfUpdateNotice notice = SelfUpdateRules.Notice(false, inWorld);
                foreach (string text in new[] { notice.Headline, notice.Full, notice.Short })
                {
                    Assert.DoesNotContain("update", text, StringComparison.OrdinalIgnoreCase);
                }
            }
        }

        [Fact]
        public void Notice_ShortTextDiffersBetweenMenuAndWorld()
        {
            foreach (bool newer in new[] { false, true })
            {
                Assert.NotEqual(SelfUpdateRules.Notice(newer, false).Short, SelfUpdateRules.Notice(newer, true).Short);
            }
        }

        [Fact]
        public void Notice_IsAsciiOnly()
        {
            foreach (bool newer in new[] { false, true })
            foreach (bool inWorld in new[] { false, true })
            {
                SelfUpdateNotice notice = SelfUpdateRules.Notice(newer, inWorld);
                Assert.All(notice.Headline + notice.Full + notice.Short, c => Assert.InRange(c, ' ', '~'));
            }
        }

        [Theory]
        [InlineData("2.0.0", "1.0.0", true)]
        [InlineData("1.10.0", "1.9.0", true)]
        [InlineData("2.0.0", "2.0.0-rc.1", true)]
        [InlineData("2.0.0-rc.2", "2.0.0-rc.1", true)]
        [InlineData("1.0.0", "2.0.0", false)]
        [InlineData("2.0.0-rc.1", "2.0.0", false)]
        [InlineData("custom-build", "1.0.0", false)]
        public void CompareVersions_TellsAnUpdateFromARollback(string selected, string running, bool update)
        {
            // The comparison SelfUpdate.Notice (game types, not covered) bases "newer" on.
            Assert.Equal(update, ModUpdateRules.CompareVersions(selected, running) > 0);
        }
    }
}
