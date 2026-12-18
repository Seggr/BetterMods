using System;
using System.Diagnostics;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace BetterMods.Diagnostics
{
    /// <summary>
    /// BCL-only, test-linkable: times BetterMods' own mod DB requests (<c>Updates.ModDbClient</c>) and hands
    /// one <see cref="HttpRecord"/> per request to a sink. Inserted into the client's handler chain only
    /// when recording is on at the moment the shared client is created.
    /// <para>
    /// The duration is up to the RESPONSE HEADERS: <c>HttpClient</c> reads a buffered body after the
    /// handler chain has returned, so body download time is not included. A failure (exception) is
    /// observed with an exception filter that returns false - the exception propagates untouched. The
    /// URL is reduced to host + path; the query never leaves this class.
    /// </para>
    /// </summary>
    public sealed class DiagnosticsHttpHandler : DelegatingHandler
    {
        private readonly Action<HttpRecord> sink;

        public DiagnosticsHttpHandler(HttpMessageHandler inner, Action<HttpRecord> sink)
            : base(inner)
        {
            this.sink = sink;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            long start = Stopwatch.GetTimestamp();
            long t = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            try
            {
                HttpResponseMessage response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
                Report(request, t, start, (int)response.StatusCode, response.IsSuccessStatusCode, null);
                return response;
            }
            catch (Exception e) when (Observe(request, t, start, e))
            {
                // Never reached: Observe always returns false.
                throw;
            }
        }

        private bool Observe(HttpRequestMessage request, long t, long start, Exception e)
        {
            string error = e is OperationCanceledException ? "canceled" : e.GetType().Name;
            Report(request, t, start, null, false, error);
            return false;
        }

        private void Report(HttpRequestMessage request, long t, long start, int? status, bool ok, string error)
        {
            try
            {
                if (sink == null) return;

                DiagnosticsRules.TryUrlParts(request?.RequestUri, out string host, out string path);
                sink(new HttpRecord
                {
                    T = t,
                    Method = request?.Method?.Method ?? "GET",
                    Host = host ?? "",
                    Path = path ?? "",
                    Status = status,
                    Ms = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency,
                    Ok = ok,
                    Err = error
                });
            }
            catch (Exception)
            {
                // Recording must never change what the request does.
            }
        }
    }
}
