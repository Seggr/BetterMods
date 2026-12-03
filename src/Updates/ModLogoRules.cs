using System;
using System.Collections.Generic;

namespace BetterMods.Updates
{
    /// <summary>What to do with a logo image once it has been decoded, based only on its size.</summary>
    public enum LogoSizeDecision
    {
        /// <summary>Small enough to upload as-is.</summary>
        Ok,

        /// <summary>Larger than the preferred side but within the hard cap; upload anyway (the row letterboxes it at draw).</summary>
        Downscale,

        /// <summary>Degenerate, or past the hard cap; refuse it and draw the placeholder.</summary>
        Reject
    }

    /// <summary>
    /// The pure rules behind the browser's logo thumbnails: which logo urls may be fetched, which
    /// cached texture to evict when the cache is full, and whether a decoded image is a size worth
    /// uploading. No GUI, no I/O, no game types; safe to unit-test.
    /// <para>
    /// Logos only ever come from the mod DB's own CDN. The allow-list is a single host, https only -
    /// the same shape as <see cref="ModUpdateRules.IsAllowedDownloadUri"/>, deliberately tighter
    /// (that one also allows <c>mods.vintagestory.at</c> for the redirecting download address; a logo
    /// url is a direct CDN link and never needs it).
    /// </para>
    /// </summary>
    public static class ModLogoRules
    {
        /// <summary>The only host a logo may be fetched from.</summary>
        public const string LogoHost = "moddbcdn.vintagestory.at";

        /// <summary>The mod DB CDN host - direct image links (logos, screenshots, description images).</summary>
        public const string ImageHostCdn = "moddbcdn.vintagestory.at";

        /// <summary>The mod DB site host - some description images are served from under it.</summary>
        public const string ImageHostSite = "mods.vintagestory.at";

        /// <summary>
        /// True when <paramref name="url"/> is an absolute https url on <see cref="LogoHost"/>, default
        /// port, no user-info. Everything else (http, another host, a relative url, junk) is refused.
        /// Never throws.
        /// </summary>
        public static bool IsAllowedLogoUrl(string url)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(url)) return false;
                if (!Uri.TryCreate(url, UriKind.Absolute, out Uri uri)) return false;
                if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return false;
                if (!uri.IsDefaultPort || !string.IsNullOrEmpty(uri.UserInfo)) return false;

                return string.Equals(uri.IdnHost, LogoHost, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>GitHub's image-serving CDN suffix: <c>raw.</c>, <c>user-images.</c>, <c>camo.</c> and the signed redirect targets (<c>private-user-images.</c>, <c>objects.</c>, ...) all end in this.</summary>
        public const string GitHubImageHostSuffix = ".githubusercontent.com";

        /// <summary>GitHub proper - inline attachment urls live under <c>github.com/&lt;owner&gt;/&lt;repo&gt;/assets/...</c> (they 302 to a <see cref="GitHubImageHostSuffix"/> host).</summary>
        public const string GitHubHost = "github.com";

        /// <summary>
        /// True when <paramref name="url"/> is an absolute https url, default port, no user-info, on a
        /// host an inline description/screenshot image MAY be auto-fetched from:
        /// <list type="bullet">
        /// <item>the mod DB CDN (<see cref="ImageHostCdn"/>) or the mod DB site (<see cref="ImageHostSite"/>),
        /// unconditionally - mod-DB-hosted images including <c>.svg</c>, unchanged;</item>
        /// <item>a GitHub image host (any <c>*<see cref="GitHubImageHostSuffix"/></c>, i.e. raw /
        /// user-images / camo / the signed redirect targets), or a <see cref="GitHubHost"/> url with an
        /// <c>/assets/</c> path segment - but ONLY when the path is not a <c>.svg</c> (SkiaSharp cannot
        /// decode SVG, so a GitHub <c>.svg</c> stays a clickable placeholder link instead).</item>
        /// </list>
        /// Still a closed allow-list: a description is third-party HTML, so an image on ANY other host is
        /// never fetched automatically (it degrades to a clickable placeholder the player opens through
        /// the trusted-open link flow). Everything else (http, another host, a relative url, junk) is
        /// refused. Never throws.
        /// </summary>
        public static bool IsAllowedImageHost(string url)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(url)) return false;
                if (!Uri.TryCreate(url, UriKind.Absolute, out Uri uri)) return false;
                if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return false;
                if (!uri.IsDefaultPort || !string.IsNullOrEmpty(uri.UserInfo)) return false;

                string host = uri.IdnHost;

                // Mod DB hosts: unchanged, SVG included.
                if (string.Equals(host, ImageHostCdn, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(host, ImageHostSite, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                // GitHub image hosts: never SVG (SkiaSharp cannot decode it).
                if (uri.AbsolutePath.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)) return false;

                if (host.EndsWith(GitHubImageHostSuffix, StringComparison.OrdinalIgnoreCase)) return true;
                if (string.Equals(host, GitHubHost, StringComparison.OrdinalIgnoreCase) && HasAssetsSegment(uri.AbsolutePath)) return true;

                return false;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>True when <paramref name="path"/> has an <c>assets</c> path segment (a GitHub inline-attachment url, e.g. <c>/owner/repo/assets/123/x.png</c>).</summary>
        private static bool HasAssetsSegment(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            foreach (string segment in path.Split('/'))
            {
                if (string.Equals(segment, "assets", StringComparison.OrdinalIgnoreCase)) return true;
            }

            return false;
        }

        /// <summary>
        /// The least-recently-used key to drop before inserting one more, or null when the cache still
        /// fits within <paramref name="capacity"/>. <paramref name="accessOrder"/> maps each cached key
        /// to a monotonic "last touched" counter (higher = more recent). Ties break on the key for a
        /// deterministic result. Never throws.
        /// </summary>
        public static string PickEviction(IReadOnlyDictionary<string, long> accessOrder, int capacity)
        {
            if (accessOrder == null || capacity < 0) return null;
            if (accessOrder.Count <= capacity) return null;

            string victim = null;
            long best = long.MaxValue;
            foreach (KeyValuePair<string, long> pair in accessOrder)
            {
                if (pair.Value < best || (pair.Value == best && string.CompareOrdinal(pair.Key, victim) < 0))
                {
                    best = pair.Value;
                    victim = pair.Key;
                }
            }

            return victim;
        }

        /// <summary>
        /// Whether a <paramref name="width"/> x <paramref name="height"/> decoded image is worth
        /// uploading: <see cref="LogoSizeDecision.Ok"/> up to <paramref name="preferredSide"/> per side,
        /// <see cref="LogoSizeDecision.Downscale"/> up to <paramref name="rejectSide"/> (uploaded as-is,
        /// the row scales it down to its box at draw time), and <see cref="LogoSizeDecision.Reject"/>
        /// for a degenerate or over-cap image. Never throws.
        /// </summary>
        public static LogoSizeDecision DecideDecodedSize(int width, int height, int preferredSide, int rejectSide)
        {
            if (width <= 0 || height <= 0) return LogoSizeDecision.Reject;

            int max = Math.Max(width, height);
            if (rejectSide > 0 && max > rejectSide) return LogoSizeDecision.Reject;
            if (preferredSide > 0 && max > preferredSide) return LogoSizeDecision.Downscale;
            return LogoSizeDecision.Ok;
        }
    }
}
