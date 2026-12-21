using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using BetterMods.Localization;

namespace BetterMods.Updates
{
    /// <summary>A mod DB request that failed in a way worth telling the player about.</summary>
    public sealed class ModDbException : Exception
    {
        /// <summary>What went wrong, for the player; <see cref="Exception.Message"/> is its English.</summary>
        public readonly TrMessage Text;

        public ModDbException(Func<string> build)
            : this(Tr.Both(build))
        {
        }

        /// <summary>English only: for a request whose failures are logged and never shown (logos, images, comment authors).</summary>
        public ModDbException(string logged)
            : this(TrMessage.Raw(logged))
        {
        }

        private ModDbException(TrMessage text)
            : base(text.English)
        {
            Text = text;
        }

        /// <summary>Why a request failed: a <see cref="ModDbException"/>'s own text, else "unexpected error".</summary>
        public static TrMessage Reason(Exception e)
        {
            return e?.GetBaseException() is ModDbException known ? known.Text : Tr.Both(() => Tr.T("unexpected error"));
        }
    }

    /// <summary>
    /// The network half of the update feature: the <c>install-information</c> query and the file
    /// download. Background threads only; nothing here touches the game.
    /// <para>
    /// Deliberately not <c>ModDbUtil</c>/<c>VSWebClient</c>: <c>FetchModInstallInformation</c> throws
    /// the whole answer away on an HTTP 400 and cannot be chunked, <c>VSWebClient.DownloadAsync</c>
    /// never looks at the HTTP status (an error page is written into the <c>.zip</c>) and reports
    /// timeouts as plain errors, and <c>DownloadModAsync</c> writes the server's file name unsanitised
    /// and leaves a truncated file behind on a dropped connection. See NOTES, "Mod DB".
    /// </para>
    /// </summary>
    internal static class ModDbClient
    {
        /// <summary>Per query. The answer is a few kilobytes.</summary>
        private static readonly TimeSpan QueryTimeout = TimeSpan.FromSeconds(20);

        /// <summary>Per file, start to finish. Large content mods run to a few hundred megabytes.</summary>
        private static readonly TimeSpan DownloadTimeout = TimeSpan.FromMinutes(15);

        /// <summary>Hard cap on a single download, whatever the server announces.</summary>
        private const long MaxDownloadBytes = 1024L * 1024L * 1024L;

        /// <summary>Hard cap on a single logo image, whatever the server announces. Logos are thumbnails.</summary>
        private const long MaxLogoBytes = 4L * 1024L * 1024L;

        /// <summary>Hard cap on a single inline/screenshot image, whatever the server announces (screenshots are larger than logos).</summary>
        private const long MaxImageBytes = 12L * 1024L * 1024L;

        /// <summary>Hard cap on a mod's public HTML page, whatever the server announces (real pages are tens of KB).</summary>
        private const long MaxPageBytes = 8L * 1024L * 1024L;

        private static readonly Lazy<HttpClient> Http = new Lazy<HttpClient>(CreateClient, LazyThreadSafetyMode.ExecutionAndPublication);

        private static HttpClient CreateClient()
        {
            // SocketsHttpHandler never follows an https -> http redirect, so the transport cannot be
            // downgraded behind our back; the final address is still checked after every download.
            SocketsHttpHandler handler = new SocketsHttpHandler
            {
                AllowAutoRedirect = true,
                MaxAutomaticRedirections = 5,
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
                PooledConnectionLifetime = TimeSpan.FromMinutes(5)
            };

            // Opt-in diagnostics: time every request (host + path, status, duration) - only when recording this
            // launch. The client is created on first use, after the setting was read at startup.
            HttpMessageHandler chain = handler;
            if (Diagnostics.DiagnosticsRecorder.Active)
            {
                chain = new Diagnostics.DiagnosticsHttpHandler(handler, Diagnostics.DiagnosticsRecorder.Enqueue);
            }

            HttpClient client = new HttpClient(chain) { Timeout = Timeout.InfiniteTimeSpan };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("BetterMods-VintageStory-ModManager");
            return client;
        }

        /// <summary>
        /// One <c>install-information</c> request. Throws <see cref="ModDbException"/> for anything but
        /// a readable 2xx answer, and <see cref="OperationCanceledException"/> only when
        /// <paramref name="cancel"/> fired.
        /// </summary>
        public static async Task<Dictionary<string, ModDbEntry>> QueryAsync(
            string modDbUrl, IReadOnlyList<string> specs, string gameVersion, CancellationToken cancel)
        {
            Uri uri = ApiUri(modDbUrl, "v2/mods/install-information?" + ModUpdateRules.BuildQuery(specs, gameVersion));

            using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(QueryTimeout);

            try
            {
                using HttpResponseMessage response = await Http.Value.GetAsync(uri, HttpCompletionOption.ResponseContentRead, timeout.Token).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    throw new ModDbException(() => Tr.T("the mod DB answered HTTP {0}", (int)response.StatusCode));
                }

                string body = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
                return ModUpdateRules.ParseInstallInformation(body) ?? throw new ModDbException(() => Tr.T("the mod DB answer could not be read"));
            }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
            {
                throw new ModDbException(() => Tr.T("the mod DB did not answer in time"));
            }
            catch (HttpRequestException e)
            {
                throw new ModDbException(() => Tr.T("the mod DB could not be reached ({0})", ModUpdateRules.DisplayLine(e.Message, 80)));
            }
        }

        /// <summary>
        /// One v1 <c>api/mod/&lt;modid&gt;</c> request, for the mod page button. Returns the body, or null
        /// when the DB answered 404 for the id. Throws <see cref="ModDbException"/> for anything else
        /// that is not a readable 2xx answer.
        /// </summary>
        public static async Task<string> FetchModAsync(string modDbUrl, string modId, CancellationToken cancel)
        {
            Uri uri = ApiUri(modDbUrl, "mod/" + Uri.EscapeDataString(modId ?? ""));

            using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(QueryTimeout);

            try
            {
                using HttpResponseMessage response = await Http.Value.GetAsync(uri, HttpCompletionOption.ResponseContentRead, timeout.Token).ConfigureAwait(false);
                if (response.StatusCode == HttpStatusCode.NotFound) return null;
                if (!response.IsSuccessStatusCode)
                {
                    throw new ModDbException(() => Tr.T("the mod DB answered HTTP {0}", (int)response.StatusCode));
                }

                return await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
            {
                throw new ModDbException(() => Tr.T("the mod DB did not answer in time"));
            }
            catch (HttpRequestException e)
            {
                throw new ModDbException(() => Tr.T("the mod DB could not be reached ({0})", ModUpdateRules.DisplayLine(e.Message, 80)));
            }
        }

        /// <summary>
        /// One <c>api/mods</c> request (the all-mods list, for the in-game browser), with the query
        /// string <see cref="ModBrowseRules.BuildModsQuery"/> builds (may be empty, i.e. the whole
        /// list). Returns the body. Throws <see cref="ModDbException"/> for anything that is not a
        /// readable 2xx answer.
        /// <para>
        /// The list is a few megabytes, so it is fetched at most once per session
        /// (<see cref="ModDbListCatalog"/>). The same 20 s query timeout as the smaller requests - the
        /// cap is deliberate; a mod DB that cannot send the list in 20 s has failed.
        /// </para>
        /// </summary>
        public static async Task<string> FetchModsAsync(string modDbUrl, string query, CancellationToken cancel)
        {
            string action = string.IsNullOrWhiteSpace(query) ? "mods" : "mods?" + query;
            Uri uri = ApiUri(modDbUrl, action);

            using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(QueryTimeout);

            try
            {
                using HttpResponseMessage response = await Http.Value.GetAsync(uri, HttpCompletionOption.ResponseContentRead, timeout.Token).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    throw new ModDbException(() => Tr.T("the mod DB answered HTTP {0}", (int)response.StatusCode));
                }

                return await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
            {
                throw new ModDbException(() => Tr.T("the mod DB did not answer in time"));
            }
            catch (HttpRequestException e)
            {
                throw new ModDbException(() => Tr.T("the mod DB could not be reached ({0})", ModUpdateRules.DisplayLine(e.Message, 80)));
            }
        }

        /// <summary>
        /// One v1 <c>api/comments/&lt;assetid&gt;</c> request, for the browser's read-only comments
        /// panel. Keyed on the ASSET id, not the mod id. Returns the body, or null when the DB answered
        /// 404 for the asset. Throws <see cref="ModDbException"/> for anything else that is not a
        /// readable 2xx answer. Same hardened GET as the other queries; the list is capped client-side
        /// (<see cref="ModBrowseRules.MaxComments"/>), but the 20 s query timeout still bounds the read.
        /// </summary>
        public static async Task<string> FetchCommentsAsync(string modDbUrl, int assetId, CancellationToken cancel)
        {
            Uri uri = ApiUri(modDbUrl, "comments/" + assetId.ToString(System.Globalization.CultureInfo.InvariantCulture));

            using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(QueryTimeout);

            try
            {
                using HttpResponseMessage response = await Http.Value.GetAsync(uri, HttpCompletionOption.ResponseContentRead, timeout.Token).ConfigureAwait(false);
                if (response.StatusCode == HttpStatusCode.NotFound) return null;
                if (!response.IsSuccessStatusCode)
                {
                    throw new ModDbException(() => Tr.T("the mod DB answered HTTP {0}", (int)response.StatusCode));
                }

                return await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
            {
                throw new ModDbException(() => Tr.T("the mod DB did not answer in time"));
            }
            catch (HttpRequestException e)
            {
                throw new ModDbException(() => Tr.T("the mod DB could not be reached ({0})", ModUpdateRules.DisplayLine(e.Message, 80)));
            }
        }

        /// <summary>
        /// One GET of a mod's PUBLIC HTML page (not an <c>api/</c> endpoint), for the browser's
        /// comment-author scrape. <paramref name="pageUrl"/> is the address
        /// <see cref="ModUpdateRules.BuildModPageUrl"/> built under the configured root; it is re-checked
        /// here to be https and on the SAME host as <paramref name="modDbUrl"/>, before the request and
        /// again after any redirect, so the scrape can never be pointed off the mod DB. Returns the HTML,
        /// or null for a 404. The <see cref="MaxPageBytes"/> cap is enforced against the announced length
        /// and again while reading. Throws <see cref="ModDbException"/> for anything else. Background
        /// threads only.
        /// </summary>
        public static async Task<string> FetchModPageHtmlAsync(string modDbUrl, string pageUrl, CancellationToken cancel)
        {
            string root = ModUpdateRules.HttpsModDbRoot(modDbUrl);
            if (root == null) throw new ModDbException(() => Tr.T("the configured mod DB address is not https"));
            if (!Uri.TryCreate(pageUrl, UriKind.Absolute, out Uri uri) || uri.Scheme != Uri.UriSchemeHttps)
            {
                throw new ModDbException("the mod page address is not https");
            }

            Uri rootUri = new Uri(root, UriKind.Absolute);
            if (!string.Equals(uri.Host, rootUri.Host, StringComparison.OrdinalIgnoreCase))
            {
                throw new ModDbException("the mod page is not on the configured mod DB host");
            }

            using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(QueryTimeout);

            try
            {
                using HttpResponseMessage response = await Http.Value.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
                if (response.StatusCode == HttpStatusCode.NotFound) return null;
                if (!response.IsSuccessStatusCode)
                {
                    throw new ModDbException("the mod page answered HTTP " + (int)response.StatusCode);
                }

                // The final (post-redirect) address decides where the bytes actually came from.
                if (!string.Equals(response.RequestMessage?.RequestUri?.Host, rootUri.Host, StringComparison.OrdinalIgnoreCase))
                {
                    throw new ModDbException("the mod page was redirected off the configured mod DB host");
                }

                long? announced = response.Content.Headers.ContentLength;
                if (announced > MaxPageBytes) throw new ModDbException("the mod page is unreasonably large");

                long total = 0;
                using Stream source = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
                using MemoryStream buffer = new MemoryStream(announced.HasValue && announced.Value > 0 ? (int)Math.Min(announced.Value, MaxPageBytes) : 65536);
                byte[] chunk = new byte[65536];
                int read;
                while ((read = await source.ReadAsync(chunk, 0, chunk.Length, timeout.Token).ConfigureAwait(false)) > 0)
                {
                    total += read;
                    if (total > MaxPageBytes) throw new ModDbException("the mod page is unreasonably large");
                    buffer.Write(chunk, 0, read);
                }

                return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
            }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
            {
                throw new ModDbException("the mod page did not answer in time");
            }
            catch (HttpRequestException e)
            {
                throw new ModDbException("the mod page could not be reached (" + ModUpdateRules.DisplayLine(e.Message, 80) + ")");
            }
        }

        /// <summary>
        /// One <c>api/gameversions</c> request, for the tier-2 update check. Returns the body. Throws
        /// <see cref="ModDbException"/> for anything that is not a readable 2xx answer.
        /// </summary>
        public static async Task<string> FetchGameVersionsAsync(string modDbUrl, CancellationToken cancel)
        {
            Uri uri = ApiUri(modDbUrl, "gameversions");

            using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(QueryTimeout);

            try
            {
                using HttpResponseMessage response = await Http.Value.GetAsync(uri, HttpCompletionOption.ResponseContentRead, timeout.Token).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    throw new ModDbException(() => Tr.T("the mod DB answered HTTP {0}", (int)response.StatusCode));
                }

                return await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
            {
                throw new ModDbException(() => Tr.T("the mod DB did not answer in time"));
            }
            catch (HttpRequestException e)
            {
                throw new ModDbException(() => Tr.T("the mod DB could not be reached ({0})", ModUpdateRules.DisplayLine(e.Message, 80)));
            }
        }

        /// <summary>
        /// Fetches a mod DB logo image as raw bytes, for the browser's row thumbnails. The host MUST be
        /// <see cref="ModLogoRules.LogoHost"/> (https only), both before the request and after any
        /// redirect, or it throws <see cref="ModDbException"/> and nothing is read. The
        /// <see cref="MaxLogoBytes"/> cap is enforced against the announced length and again while
        /// reading, so an over-large or mislabelled image cannot exhaust memory. Background threads
        /// only; nothing here touches the game or decodes the image. Returns the bytes, never null.
        /// </summary>
        public static async Task<byte[]> FetchLogoBytesAsync(string url, CancellationToken cancel)
        {
            if (!ModLogoRules.IsAllowedLogoUrl(url))
            {
                throw new ModDbException("the logo address is not on the official mod DB CDN");
            }

            Uri uri = new Uri(url, UriKind.Absolute);

            using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(QueryTimeout);

            try
            {
                using HttpResponseMessage response = await Http.Value.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    throw new ModDbException("the logo answered HTTP " + (int)response.StatusCode);
                }

                // The final (post-redirect) address decides who we actually took bytes from.
                if (!ModLogoRules.IsAllowedLogoUrl(response.RequestMessage?.RequestUri?.AbsoluteUri))
                {
                    throw new ModDbException("the logo was redirected away from the official mod DB CDN");
                }

                long? announced = response.Content.Headers.ContentLength;
                if (announced > MaxLogoBytes) throw new ModDbException("the logo is unreasonably large");

                long total = 0;
                using Stream source = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
                using MemoryStream buffer = new MemoryStream(announced.HasValue && announced.Value > 0 ? (int)Math.Min(announced.Value, MaxLogoBytes) : 16384);
                byte[] chunk = new byte[16384];
                int read;
                while ((read = await source.ReadAsync(chunk, 0, chunk.Length, timeout.Token).ConfigureAwait(false)) > 0)
                {
                    total += read;
                    if (total > MaxLogoBytes) throw new ModDbException("the logo is unreasonably large");
                    buffer.Write(chunk, 0, read);
                }

                if (total == 0) throw new ModDbException("the logo was empty");
                return buffer.ToArray();
            }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
            {
                throw new ModDbException("the logo did not arrive in time");
            }
            catch (HttpRequestException e)
            {
                throw new ModDbException("the logo could not be reached (" + ModUpdateRules.DisplayLine(e.Message, 80) + ")");
            }
        }

        /// <summary>
        /// Fetches an inline description or screenshot image as raw bytes, for the browser's rich-text
        /// image components. The host MUST pass <see cref="ModLogoRules.IsAllowedImageHost"/> (https only,
        /// the two mod DB hosts), both before the request and after any redirect, or it throws
        /// <see cref="ModDbException"/> and nothing is read. The <see cref="MaxImageBytes"/> cap is
        /// enforced against the announced length and again while reading, so an over-large or mislabelled
        /// image cannot exhaust memory. Background threads only; nothing here touches the game or decodes
        /// the image. Returns the bytes, never null.
        /// <para>
        /// A direct sibling of <see cref="FetchLogoBytesAsync"/>, deliberately separate so the logo path
        /// keeps its tighter CDN-only host-lock while the description path takes the wider (still closed)
        /// two-host allow-list; neither can be pointed off the mod DB.
        /// </para>
        /// </summary>
        public static async Task<byte[]> FetchImageBytesAsync(string url, CancellationToken cancel)
        {
            if (!ModLogoRules.IsAllowedImageHost(url))
            {
                throw new ModDbException("the image address is not on an allowed mod DB host");
            }

            Uri uri = new Uri(url, UriKind.Absolute);

            using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(QueryTimeout);

            try
            {
                using HttpResponseMessage response = await Http.Value.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    throw new ModDbException("the image answered HTTP " + (int)response.StatusCode);
                }

                // The final (post-redirect) address decides who we actually took bytes from.
                if (!ModLogoRules.IsAllowedImageHost(response.RequestMessage?.RequestUri?.AbsoluteUri))
                {
                    throw new ModDbException("the image was redirected away from an allowed mod DB host");
                }

                long? announced = response.Content.Headers.ContentLength;
                if (announced > MaxImageBytes) throw new ModDbException("the image is unreasonably large");

                long total = 0;
                using Stream source = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
                using MemoryStream buffer = new MemoryStream(announced.HasValue && announced.Value > 0 ? (int)Math.Min(announced.Value, MaxImageBytes) : 65536);
                byte[] chunk = new byte[65536];
                int read;
                while ((read = await source.ReadAsync(chunk, 0, chunk.Length, timeout.Token).ConfigureAwait(false)) > 0)
                {
                    total += read;
                    if (total > MaxImageBytes) throw new ModDbException("the image is unreasonably large");
                    buffer.Write(chunk, 0, read);
                }

                if (total == 0) throw new ModDbException("the image was empty");
                return buffer.ToArray();
            }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
            {
                throw new ModDbException("the image did not arrive in time");
            }
            catch (HttpRequestException e)
            {
                throw new ModDbException("the image could not be reached (" + ModUpdateRules.DisplayLine(e.Message, 80) + ")");
            }
        }

        /// <summary>
        /// Streams <paramref name="uri"/> into <paramref name="destination"/>, which must not exist yet.
        /// Rejects a non-2xx status, a final (post-redirect) address that is not an allowed https
        /// host, an announced or actual size over the cap, and a body shorter than its announced
        /// length. The caller owns deleting the file on failure. The whole download may take
        /// <paramref name="limit"/>, or <see cref="DownloadTimeout"/>.
        /// </summary>
        public static async Task DownloadAsync(Uri uri, string destination, CancellationToken cancel, TimeSpan? limit = null)
        {
            using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            timeout.CancelAfter(limit ?? DownloadTimeout);

            try
            {
                using HttpResponseMessage response = await Http.Value.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);

                if (!response.IsSuccessStatusCode)
                {
                    throw new ModDbException(() => Tr.T("the download answered HTTP {0}", (int)response.StatusCode));
                }

                // The /download/... address redirects to the CDN; verified live, but it is the FINAL
                // address that decides who we actually took bytes from.
                if (!ModUpdateRules.IsAllowedDownloadUri(response.RequestMessage?.RequestUri))
                {
                    throw new ModDbException(() => Tr.T("the download was redirected away from the official mod DB"));
                }

                long? announced = response.Content.Headers.ContentLength;
                if (announced > MaxDownloadBytes) throw new ModDbException(() => Tr.T("the download is unreasonably large"));

                long written = 0;
                using (Stream source = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false))
                using (FileStream target = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
                {
                    byte[] buffer = new byte[81920];
                    int read;
                    while ((read = await source.ReadAsync(buffer, 0, buffer.Length, timeout.Token).ConfigureAwait(false)) > 0)
                    {
                        written += read;
                        if (written > MaxDownloadBytes) throw new ModDbException(() => Tr.T("the download is unreasonably large"));

                        await target.WriteAsync(buffer, 0, read, timeout.Token).ConfigureAwait(false);
                    }

                    await target.FlushAsync(timeout.Token).ConfigureAwait(false);
                    target.Flush(flushToDisk: true);
                }

                if (announced.HasValue && written != announced.Value)
                {
                    throw new ModDbException(() => Tr.T("the download was cut short"));
                }

                if (written == 0) throw new ModDbException(() => Tr.T("the download was empty"));
            }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
            {
                throw new ModDbException(() => Tr.T("the download timed out"));
            }
            catch (HttpRequestException e)
            {
                throw new ModDbException(() => Tr.T("the download failed ({0})", ModUpdateRules.DisplayLine(e.Message, 80)));
            }
            catch (IOException e)
            {
                throw new ModDbException(() => Tr.T("the download could not be written ({0})", ModUpdateRules.DisplayLine(e.Message, 80)));
            }
        }

        /// <summary>
        /// The API address under the configured mod DB root - <c>ModDbUtil</c>'s own
        /// <c>new Uri(modDbUrl, "api/")</c>, made tolerant of a root without its trailing slash.
        /// </summary>
        private static Uri ApiUri(string modDbUrl, string action)
        {
            string root = string.IsNullOrWhiteSpace(modDbUrl) ? "https://mods.vintagestory.at/" : modDbUrl.Trim();
            if (!root.EndsWith("/", StringComparison.Ordinal)) root += "/";

            if (!Uri.TryCreate(root, UriKind.Absolute, out Uri baseUri)
                || (baseUri.Scheme != Uri.UriSchemeHttps && baseUri.Scheme != Uri.UriSchemeHttp))
            {
                throw new ModDbException(() => Tr.T("the configured mod DB address is not a web address"));
            }

            return new Uri(new Uri(baseUri, "api/"), action);
        }
    }
}
