// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.Extensions.Logging;
using Xping.Providers.Backfill;

namespace Xping.Cli.Hosting;

/// <summary>
/// The backfill client (Spec 052 §7.4), separate from the provider API's: its 10 s fits a lookup,
/// not a backfill. Never follows a redirect, so no host other than <c>ApiUrl</c> is called except by
/// a source's own explicit second request to its provider's artifact storage (AGENTS.md's backfill
/// exception), which is why there is no host guard here: each such source checks its own host set.
/// </summary>
internal static class BackfillHttpClient
{
    /// <summary>Creates the client. Creating it makes no call.</summary>
    /// <param name="apiUrl">The provider's API; requests to any other host log their host, not their path.</param>
    /// <param name="logger">The verbose log: one line per request.</param>
    /// <returns>The client; the caller disposes it.</returns>
    public static HttpClient Create(Uri? apiUrl, ILogger logger) =>
#pragma warning disable CA2000 // The client owns the handler chain and disposes it with itself.
        Create(apiUrl, logger, TimeProvider.System, new SocketsHttpHandler { AllowAutoRedirect = false });
#pragma warning restore CA2000

    internal static HttpClient Create(Uri? apiUrl, ILogger logger, TimeProvider time, HttpMessageHandler inner)
    {
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(inner);
#pragma warning disable CA2000 // The client owns the handler chain and disposes it with itself.
        var handler = new RequestLogHandler(apiUrl, logger, time) { InnerHandler = inner };
#pragma warning restore CA2000
        return new HttpClient(handler, disposeHandler: true) { Timeout = BackfillHttp.RequestTimeout };
    }
}

/// <summary>
/// One verbose line per request: method, path without query (the host, for another host), status,
/// milliseconds. Never a header or a body.
/// </summary>
internal sealed partial class RequestLogHandler(Uri? apiUrl, ILogger logger, TimeProvider time) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        string target = Target(request.RequestUri);
        long started = time.GetTimestamp();
        try
        {
            HttpResponseMessage response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (logger.IsEnabled(LogLevel.Information))
            {
                string status = ((int)response.StatusCode).ToString(System.Globalization.CultureInfo.InvariantCulture);
                long elapsed = Elapsed(started);
                LogRequest(logger, request.Method.Method, target, status, elapsed);
            }

            return response;
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException)
        {
            if (logger.IsEnabled(LogLevel.Information))
            {
                long elapsed = Elapsed(started);
                LogRequest(logger, request.Method.Method, target, "failed", elapsed);
            }

            throw;
        }
    }

    private string Target(Uri? uri)
    {
        if (uri is null)
            return "(none)";
        bool api = apiUrl is not null
            && Uri.Compare(uri, apiUrl, UriComponents.SchemeAndServer, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) == 0;
        return api ? uri.AbsolutePath : uri.Host;
    }

    private long Elapsed(long started) => (long)time.GetElapsedTime(started).TotalMilliseconds;

    [LoggerMessage(Level = LogLevel.Information, Message = "{Method} {Target} {Status} {Milliseconds} ms")]
    private static partial void LogRequest(ILogger logger, string method, string target, string status, long milliseconds);
}
