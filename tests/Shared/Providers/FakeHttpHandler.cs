// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Net;
using System.Text;

namespace Xping.Testing.Providers;

/// <summary>
/// An HTTP handler that answers from routes a test sets and records every request: the comment
/// clients' tests make no network call (AGENTS.md). An unmatched request gets 418, which the clients
/// map to <c>Unexpected</c>, so a wrong URL fails the test rather than reaching a server.
/// </summary>
internal sealed class FakeHttpHandler : HttpMessageHandler
{
    private readonly List<Route> _routes = [];

    /// <summary>Every request, in order.</summary>
    public List<RecordedRequest> Requests { get; } = [];

    /// <summary>Answers requests whose method matches and whose escaped path is <paramref name="path"/>.</summary>
    /// <param name="method">The method.</param>
    /// <param name="path">The escaped absolute path, as the client sent it.</param>
    /// <param name="respond">The response; a later route for the same request wins.</param>
    /// <param name="query">A text the query must contain, when set.</param>
    /// <returns>This handler.</returns>
    public FakeHttpHandler On(HttpMethod method, string path, Func<RecordedRequest, HttpResponseMessage> respond, string? query = null)
    {
        _routes.Add(new Route(method, path, query, respond));
        return this;
    }

    /// <summary>A response with a JSON body and headers; <c>Content-Type</c> goes on the content.</summary>
    /// <param name="status">The status.</param>
    /// <param name="body">The body.</param>
    /// <param name="headers">The headers.</param>
    /// <returns>The response.</returns>
    public static HttpResponseMessage Respond(int status, string body = "{}", params (string Name, string Value)[] headers)
    {
        var response = new HttpResponseMessage((HttpStatusCode)status)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        foreach ((string name, string value) in headers)
        {
            if (string.Equals(name, "Content-Type", StringComparison.OrdinalIgnoreCase))
                response.Content.Headers.ContentType = System.Net.Http.Headers.MediaTypeHeaderValue.Parse(value);
            else
                response.Headers.TryAddWithoutValidation(name, value);
        }

        return response;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        string? body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        var recorded = new RecordedRequest(
            request.Method,
            request.RequestUri!,
            body,
            request.Headers.Authorization?.ToString(),
            request.Headers.UserAgent.ToString(),
            request.Headers.TryGetValues("PRIVATE-TOKEN", out IEnumerable<string>? token) ? token.Single() : null);
        Requests.Add(recorded);

        Route? route = _routes.LastOrDefault(r =>
            r.Method == request.Method
            && string.Equals(r.Path, request.RequestUri!.AbsolutePath, StringComparison.Ordinal)
            && (r.Query is null || request.RequestUri.Query.Contains(r.Query, StringComparison.Ordinal)));
        // The client owns and disposes the response.
#pragma warning disable CA2000
        return route is null ? Respond(418) : route.Respond(recorded);
#pragma warning restore CA2000
    }

    private sealed record Route(HttpMethod Method, string Path, string? Query, Func<RecordedRequest, HttpResponseMessage> Respond);
}

/// <summary>A request as the client sent it.</summary>
internal sealed record RecordedRequest(
    HttpMethod Method, Uri Uri, string? Body, string? Authorization, string UserAgent, string? PrivateToken);
