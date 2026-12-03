using System.Collections.Generic;
using BetterMods.Updates;
using Xunit;

namespace BetterMods.Tests
{
    /// <summary>
    /// Inline-image handling: <see cref="ModBrowseRules.HtmlToVtml"/>'s &lt;img&gt; rules,
    /// <see cref="ModBrowseRules.ScreenshotsVtml"/>, the image-host allow-list
    /// (<see cref="ModLogoRules.IsAllowedImageHost"/>) and screenshot capture in
    /// <see cref="ModBrowseRules.ParseModDetail"/>.
    /// </summary>
    public class ModBrowseImageRulesTests
    {
        // ================================================================ HtmlToVtml <img>

        [Fact]
        public void HtmlToVtml_AllowedHostImg_BecomesBmImgTag()
        {
            string vtml = ModBrowseRules.HtmlToVtml("<img src=\"https://moddbcdn.vintagestory.at/x.png\">");
            Assert.Contains("<bettermods-img src=\"https://moddbcdn.vintagestory.at/x.png\" />", vtml);
        }

        [Fact]
        public void HtmlToVtml_DisallowedHostImg_BecomesPlaceholderLink_NotImg()
        {
            string vtml = ModBrowseRules.HtmlToVtml("<img src=\"https://evil.example/x.png\">");
            Assert.Contains("<a href=\"https://evil.example/x.png\">[image: evil.example]</a>", vtml);
            Assert.DoesNotContain("bettermods-img", vtml);
        }

        [Fact]
        public void HtmlToVtml_HttpAllowedHostImg_IsPlaceholder_NotImg()
        {
            // http (not https) is not an allowed image host, so even moddbcdn degrades to a placeholder.
            string vtml = ModBrowseRules.HtmlToVtml("<img src=\"http://moddbcdn.vintagestory.at/x.png\">");
            Assert.DoesNotContain("bettermods-img", vtml);
            Assert.Contains("[image: moddbcdn.vintagestory.at]", vtml);
        }

        [Fact]
        public void HtmlToVtml_RelativeImg_ResolvedAgainstModDb_BecomesBmImgTag()
        {
            string vtml = ModBrowseRules.HtmlToVtml("<img src=\"/web/foo.png\">");
            Assert.Contains("<bettermods-img src=\"https://mods.vintagestory.at/web/foo.png\" />", vtml);
        }

        [Fact]
        public void HtmlToVtml_ImgWithNoOrJunkSrc_IsDropped()
        {
            string noSrc = ModBrowseRules.HtmlToVtml("<img alt=\"nothing\">");
            Assert.DoesNotContain("bettermods-img", noSrc);
            Assert.DoesNotContain("[image:", noSrc);

            string blankSrc = ModBrowseRules.HtmlToVtml("<img src=\"   \">");
            Assert.DoesNotContain("bettermods-img", blankSrc);
            Assert.DoesNotContain("[image:", blankSrc);

            // A non-http(s) scheme is neither an inline image nor a placeholder link.
            string junkSrc = ModBrowseRules.HtmlToVtml("<img src=\"javascript:x\">");
            Assert.DoesNotContain("bettermods-img", junkSrc);
            Assert.DoesNotContain("[image:", junkSrc);
        }

        // ================================================================ ScreenshotsVtml

        [Fact]
        public void ScreenshotsVtml_AllowedUrls_HeadingThenOneImgEach()
        {
            string vtml = ModBrowseRules.ScreenshotsVtml(new[]
            {
                "https://moddbcdn.vintagestory.at/a.jpg",
                "https://moddbcdn.vintagestory.at/b.jpg"
            });

            Assert.Contains("<strong>Screenshots</strong>", vtml);
            Assert.Contains("<bettermods-img src=\"https://moddbcdn.vintagestory.at/a.jpg\" />", vtml);
            Assert.Contains("<bettermods-img src=\"https://moddbcdn.vintagestory.at/b.jpg\" />", vtml);
        }

        [Fact]
        public void ScreenshotsVtml_DisallowedRelativeOrBlank_Skipped_NoHeading()
        {
            string vtml = ModBrowseRules.ScreenshotsVtml(new[]
            {
                "https://evil.example/x.png",
                "/relative.png",
                "   "
            });
            Assert.Equal("", vtml); // nothing worth showing -> not even the heading
        }

        [Fact]
        public void ScreenshotsVtml_EmptyOrNullInput_IsEmptyString()
        {
            Assert.Equal("", ModBrowseRules.ScreenshotsVtml(new string[0]));
            Assert.Equal("", ModBrowseRules.ScreenshotsVtml(null));
        }

        // ================================================================ BmImgTag constant

        [Fact]
        public void BmImgTag_IsTheNamespacedTagName()
        {
            Assert.Equal("bettermods-img", ModBrowseRules.BmImgTag);
        }

        // ================================================================ IsAllowedImageHost

        [Theory]
        // the two allowed hosts, https, default port.
        [InlineData("https://moddbcdn.vintagestory.at/x.png")]
        [InlineData("https://mods.vintagestory.at/x.png")]
        // explicit default port is fine.
        [InlineData("https://moddbcdn.vintagestory.at:443/x.png")]
        // host match is case-insensitive.
        [InlineData("https://MODS.VintageStory.AT/x.png")]
        public void IsAllowedImageHost_True_ForHttpsAllowedHosts(string url)
        {
            Assert.True(ModLogoRules.IsAllowedImageHost(url));
        }

        [Theory]
        // http scheme refused.
        [InlineData("http://moddbcdn.vintagestory.at/x.png")]
        [InlineData("http://mods.vintagestory.at/x.png")]
        // other hosts refused.
        [InlineData("https://vintagestory.at/x.png")]
        // subdomain / suffix tricks refused.
        [InlineData("https://evil-moddbcdn.vintagestory.at/x.png")]
        [InlineData("https://moddbcdn.vintagestory.at.evil.com/x.png")]
        [InlineData("https://sub.mods.vintagestory.at/x.png")]
        // non-default port refused.
        [InlineData("https://moddbcdn.vintagestory.at:8443/x.png")]
        // user-info refused.
        [InlineData("https://user@moddbcdn.vintagestory.at/x.png")]
        [InlineData("https://user:pass@mods.vintagestory.at/x.png")]
        // relative url refused.
        [InlineData("/x.png")]
        [InlineData("x.png")]
        // junk / blank refused.
        [InlineData("not a url")]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData(null)]
        public void IsAllowedImageHost_False_ForEverythingElse(string url)
        {
            Assert.False(ModLogoRules.IsAllowedImageHost(url));
        }

        [Theory]
        // GitHub image CDNs: raw, user-images, camo, and the signed redirect targets - any *.githubusercontent.com.
        [InlineData("https://raw.githubusercontent.com/owner/repo/main/x.png")]
        [InlineData("https://user-images.githubusercontent.com/123/abc.png")]
        [InlineData("https://camo.githubusercontent.com/abcdef/x.png")]
        [InlineData("https://private-user-images.githubusercontent.com/123/x.png?jwt=eyToken")]
        [InlineData("https://objects.githubusercontent.com/some/x.jpg")]
        // github.com proper, but only with an /assets/ path segment (inline attachment).
        [InlineData("https://github.com/owner/repo/assets/123/4567.png")]
        // Case-insensitive host match.
        [InlineData("https://RAW.GitHubUserContent.com/owner/repo/main/x.png")]
        public void IsAllowedImageHost_True_ForGitHubImageHostsAndAssets(string url)
        {
            Assert.True(ModLogoRules.IsAllowedImageHost(url));
        }

        [Theory]
        // The two mod DB hosts are allowed for .svg too (SkiaSharp decodes what moddb serves).
        [InlineData("https://moddbcdn.vintagestory.at/logo.svg")]
        [InlineData("https://mods.vintagestory.at/logo.svg")]
        public void IsAllowedImageHost_True_ForModDbSvg(string url)
        {
            Assert.True(ModLogoRules.IsAllowedImageHost(url));
        }

        [Theory]
        // GitHub .svg is refused (SkiaSharp cannot decode SVG), whichever GitHub shape it takes.
        [InlineData("https://raw.githubusercontent.com/owner/repo/main/icon.svg")]
        [InlineData("https://camo.githubusercontent.com/abc/icon.svg")]
        [InlineData("https://github.com/owner/repo/assets/123/icon.svg")]
        // github.com without an /assets/ segment is not an inline-image url.
        [InlineData("https://github.com/owner/repo/blob/main/x.png")]
        [InlineData("https://github.com/owner/repo/raw/main/x.png")]
        // Suffix / subdomain tricks on the GitHub CDN are refused.
        [InlineData("https://raw.githubusercontent.com.evil.com/x.png")]
        [InlineData("https://githubusercontent.com.evil/x.png")]
        // http, non-default port and user-info are refused even on an otherwise-allowed GitHub host.
        [InlineData("http://raw.githubusercontent.com/owner/repo/main/x.png")]
        [InlineData("https://raw.githubusercontent.com:8443/owner/repo/main/x.png")]
        [InlineData("https://user:pass@raw.githubusercontent.com/owner/repo/main/x.png")]
        public void IsAllowedImageHost_False_ForGitHubSvgAndNonAssetAndTricks(string url)
        {
            Assert.False(ModLogoRules.IsAllowedImageHost(url));
        }

        // ================================================================ ParseModDetail screenshots

        [Fact]
        public void ParseModDetail_CapturesScreenshotMainfiles_AndBareStrings()
        {
            string json = """
            {
              "statuscode": "200",
              "mod": {
                "modid": 1,
                "name": "X",
                "screenshots": [
                  { "fileid": 1, "mainfile": "https://moddbcdn.vintagestory.at/s1.jpg", "filename": "s1.jpg" },
                  { "fileid": 2, "mainfile": "https://moddbcdn.vintagestory.at/s2.jpg" },
                  "https://moddbcdn.vintagestory.at/s3.jpg",
                  { "fileid": 3 }
                ]
              }
            }
            """;
            ModDetail detail = ModBrowseRules.ParseModDetail(json, out bool notOnDb);
            Assert.False(notOnDb);
            Assert.NotNull(detail);
            // mainfile from objects, bare strings kept, entry with no usable url skipped, DB order preserved.
            Assert.Equal(new[]
            {
                "https://moddbcdn.vintagestory.at/s1.jpg",
                "https://moddbcdn.vintagestory.at/s2.jpg",
                "https://moddbcdn.vintagestory.at/s3.jpg"
            }, detail.ScreenshotUrls);
        }

        [Fact]
        public void ParseModDetail_NoScreenshots_IsEmptyList_NotNull()
        {
            ModDetail detail = ModBrowseRules.ParseModDetail("""{ "statuscode": "200", "mod": { "name": "X" } }""", out _);
            Assert.NotNull(detail);
            Assert.NotNull(detail.ScreenshotUrls);
            Assert.Empty(detail.ScreenshotUrls);
        }
    }
}
