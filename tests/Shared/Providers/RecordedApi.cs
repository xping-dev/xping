// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Xping.Testing.Providers;

/// <summary>
/// Answers from the recorded responses of <c>samples/providers/&lt;provider&gt;/api/</c> (Spec 047 §8) and the
/// ones a test sets. A request without an answer fails the test, so a wrong URL never goes unseen.
/// </summary>
internal sealed class RecordedApi(string provider) : HttpMessageHandler
{
    private readonly Dictionary<string, Func<CancellationToken, Task<HttpResponseMessage>>> _answers = new(StringComparer.Ordinal);

    /// <summary>Every request, in order, as <c>METHOD absolute-URI</c>.</summary>
    public List<string> Requests { get; } = [];

    /// <summary>Every request's headers, in order.</summary>
    public List<string> Headers { get; } = [];

    /// <summary>The body of a recorded response.</summary>
    public static JsonNode Body(string provider, string name) => File(provider, name)["body"]!;

    /// <summary>Serves a recorded response, at its own path and query or at <paramref name="at"/> (<c>GET /path?query</c>).</summary>
    public RecordedApi Serve(string name, string? at = null)
    {
        JsonNode file = File(provider, name);
        (string Name, string Value)[] headers =
            [.. file["headers"]!.AsObject().Select(header => (header.Key, header.Value!.GetValue<string>()))];

        // A body that isn't JSON (a sign-in page) is recorded as a string.
        JsonNode body = file["body"]!;
        string text = body.GetValueKind() == JsonValueKind.String ? body.GetValue<string>() : body.ToJsonString();
        return On(at ?? file["request"]!.GetValue<string>(), file["status"]!.GetValue<int>(), text, headers);
    }

    /// <summary>Serves a response a test writes.</summary>
    public RecordedApi On(string request, int status, string body = "{}", params (string Name, string Value)[] headers) =>
        On(request, _ => Task.FromResult(Respond(status, body, headers)));

    /// <summary>Serves several responses in turn; the last one repeats.</summary>
    public RecordedApi InTurn(string request, params (int Status, string Body)[] responses)
    {
        int next = 0;
        return On(request, _ =>
        {
            (int status, string body) = responses[Math.Min(next++, responses.Length - 1)];
            return Task.FromResult(Respond(status, body));
        });
    }

    public RecordedApi On(string request, Func<CancellationToken, Task<HttpResponseMessage>> answer)
    {
        _answers[request] = answer;
        return this;
    }

    public static HttpResponseMessage Respond(int status, string body, params (string Name, string Value)[] headers)
    {
        string? type = headers.FirstOrDefault(header => header.Name.Equals("content-type", StringComparison.OrdinalIgnoreCase)).Value;
        var content = new StringContent(body, Encoding.UTF8);
        content.Headers.ContentType = MediaTypeHeaderValue.Parse(type ?? "application/json");
        var response = new HttpResponseMessage((HttpStatusCode)status) { Content = content };
        foreach ((string name, string value) in headers)
        {
            if (!name.StartsWith("content-", StringComparison.OrdinalIgnoreCase))
                response.Headers.TryAddWithoutValidation(name, value);
        }

        return response;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add($"{request.Method} {request.RequestUri!.AbsoluteUri}");
        Headers.Add(request.Headers.ToString());
        string key = $"{request.Method} {request.RequestUri.PathAndQuery}";
        if (!_answers.TryGetValue(key, out Func<CancellationToken, Task<HttpResponseMessage>>? answer))
            Assert.Fail($"No recorded response for {key}.");
        return await answer(cancellationToken).ConfigureAwait(false);
    }

    private static JsonNode File(string provider, string name) =>
        JsonNode.Parse(System.IO.File.ReadAllText(RepositoryPaths.Combine("samples", "providers", provider, "api", name + ".json")))!;
}
