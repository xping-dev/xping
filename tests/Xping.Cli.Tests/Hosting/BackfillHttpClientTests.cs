// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Net;
using Microsoft.Extensions.Logging;
using Xping.Cli.Hosting;
using Xping.Providers.Backfill;

namespace Xping.Cli.Tests.Hosting;

public sealed class BackfillHttpClientTests
{
    private static readonly Uri ApiUrl = new("https://api.github.com");

    [Fact]
    public async Task EachRequestLogsItsMethodPathAndStatusButNoQueryOrHeader()
    {
        var logger = new LinesLogger();
        using HttpClient client = Client(logger, HttpStatusCode.Found);
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com/repos/acme/shop/actions/runs?per_page=100&token=secret");
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", "ghs_secret");

        using HttpResponseMessage response = await client.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Found, response.StatusCode);
        string line = Assert.Single(logger.Lines);
        Assert.Matches(@"^GET /repos/acme/shop/actions/runs 302 \d+ ms$", line);
    }

    [Fact]
    public async Task ARequestToAnotherHostLogsItsHostNotItsPath()
    {
        var logger = new LinesLogger();
        using HttpClient client = Client(logger, HttpStatusCode.OK);

        using HttpResponseMessage response = await client.GetAsync(
            new Uri("https://productionresultssa1.blob.core.windows.net/actions-results/abc/artifact.zip?sig=secret"),
            TestContext.Current.CancellationToken);

        Assert.Matches(@"^GET productionresultssa1\.blob\.core\.windows\.net 200 \d+ ms$", Assert.Single(logger.Lines));
    }

    [Fact]
    public async Task AFailedRequestIsLoggedAndRethrown()
    {
        var logger = new LinesLogger();
        using HttpClient client = Client(logger, null);

        await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync(new Uri("https://api.github.com/x"), TestContext.Current.CancellationToken));

        Assert.Matches(@"^GET /x failed \d+ ms$", Assert.Single(logger.Lines));
    }

    [Fact]
    public void TheClientHasTheRequestBudget()
    {
        using HttpClient client = BackfillHttpClient.Create(ApiUrl, new LinesLogger());

        Assert.Equal(BackfillHttp.RequestTimeout, client.Timeout);
    }

#pragma warning disable CA2000 // The client owns the handler and disposes it with itself.
    private static HttpClient Client(LinesLogger logger, HttpStatusCode? status) =>
        BackfillHttpClient.Create(ApiUrl, logger, TimeProvider.System, new Answer(status));
#pragma warning restore CA2000

    private sealed class Answer(HttpStatusCode? status) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            status is { } code
                ? Task.FromResult(new HttpResponseMessage(code))
                : throw new HttpRequestException("unreachable");
    }

    private sealed class LinesLogger : ILogger
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Add(formatter(state, exception));
    }
}
