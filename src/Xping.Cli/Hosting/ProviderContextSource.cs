// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.Extensions.Logging;
using Xping.Core.Diagnostics;
using Xping.Providers;
using Xping.Providers.Comments;
using Xping.Providers.Environment;
using Xping.Providers.Summary;

namespace Xping.Cli.Hosting;

/// <summary>
/// The CI provider a command runs on (Spec 008 §8): detects it once per command, registers its
/// secrets with <see cref="Redaction"/> as soon as they are read, and derives the capabilities.
/// </summary>
/// <remarks>
/// One instance per invocation, so a command and everything it calls see the same context. The
/// API lookups (§6) are not run here: each command asks <see cref="ProviderContextLookups"/> for
/// only the fields it uses.
/// </remarks>
internal sealed partial class ProviderContextSource(
    IEnvironmentVariableProvider environment,
    IEnumerable<ICiProviderAdapter> adapters,
    ILogger<ProviderContextSource> logger) : IDisposable
{
    // The provider API's only client (§6): 10 s per call, and a redirect is a failed lookup, so no
    // host other than ApiUrl is ever called. Created only when a provider is detected (the API is
    // built then); a local or ambiguous run creates none. Creating it makes no call.
    private static readonly TimeSpan ApiTimeout = TimeSpan.FromSeconds(10);

    private HttpClient? _http;
    private ProviderResolution? _resolution;
    private ProviderChoice _choice;

    /// <summary>Detects the provider and reads its context, once; later calls return the same result.</summary>
    /// <param name="choice">The <c>--provider</c> value.</param>
    /// <returns>The context, its secrets and API, and the detection diagnostics (XPD019, XPD020).</returns>
    /// <exception cref="InvalidOperationException">Called again with another choice.</exception>
    public ProviderResolution Resolve(ProviderChoice choice)
    {
        if (_resolution is not null)
        {
            return _choice == choice
                ? _resolution
                : throw new InvalidOperationException($"The provider was already resolved with --provider {_choice}.");
        }

        _choice = choice;
        _resolution = Detect(choice);
        return _resolution;
    }

    /// <summary>
    /// The detected provider's comment client (Spec 035 §10), on the same client as the API: 10 s per
    /// call, no redirects. Creating it makes no call.
    /// </summary>
    /// <param name="time">The clock a rate limit's reset time is measured with.</param>
    /// <returns>The client; <see langword="null"/> before <see cref="Resolve"/> or without a provider.</returns>
    public IVcsProvider? CreateCommentClient(TimeProvider time) =>
        _resolution is { Adapter: { } adapter, Context: not null } && _http is not null
            ? adapter.CreateCommentClient(_http, time)
            : null;

    /// <summary>Where the detected provider's CI summary goes (Spec 036 §4). Pure: env and the process ID.</summary>
    /// <returns>The target; <see langword="null"/> before <see cref="Resolve"/> or without a provider.</returns>
    public SummaryTarget? ReadSummaryTarget() =>
        _resolution is { Adapter: { } adapter, Context: not null }
            ? adapter.ReadSummaryTarget(environment, Environment.ProcessId)
            : null;

    public void Dispose() => _http?.Dispose();

    private ProviderResolution Detect(ProviderChoice choice)
    {
        ProviderDetectionResult detection = ProviderDetection.Detect(environment, [.. adapters], choice);
        if (detection.Adapter is null || detection.Context is null)
        {
            if (detection.IsAmbiguous)
                LogAmbiguous(logger);
            else if (choice == ProviderChoice.None)
                LogForcedLocal(logger);
            else
                LogNoProvider(logger);
            return new ProviderResolution(null, null, ProviderSecrets.None, NoProviderApi.Instance, detection.Diagnostics);
        }

        // Registered before anything below can log or fail: a token must never reach a message.
        ProviderSecrets secrets = detection.Adapter.ReadSecrets(environment);
        foreach (string secret in secrets.All)
            Redaction.AddSecret(secret);

        _http = CreateHttpClient(detection.Context.ApiUrl, logger);
        IProviderApi api = detection.Adapter.CreateApi(detection.Context, secrets, _http);
        ProviderContext context = detection.Context with
        {
            Capabilities = ProviderCapabilities.From(detection.Context, api),
        };

        if (logger.IsEnabled(LogLevel.Information))
        {
            string provider = ProviderDetection.DisplayName(context.Provider);
            LogDetected(
                logger,
                provider,
                context.Event,
                context.Repository ?? "unknown",
                context.RunId ?? "unknown",
                context.Tokens.Api ? "present" : "absent",
                context.Tokens.HistoryWriter ? "present" : "absent");
        }
        return new ProviderResolution(detection.Adapter, context, secrets, api, detection.Diagnostics);
    }

    private static HttpClient CreateHttpClient(Uri? apiUrl, ILogger logger)
    {
#pragma warning disable CA2000 // The client owns the handler chain and disposes it with itself.
        return new HttpClient(CreateHandler(apiUrl, logger), disposeHandler: true) { Timeout = ApiTimeout };
#pragma warning restore CA2000
    }

    // One verbose line per call (Spec 047 §7), over a handler that refuses redirects.
    internal static DelegatingHandler CreateHandler(Uri? apiUrl, ILogger logger) =>
        new RequestLogHandler(apiUrl, logger, TimeProvider.System)
        {
#pragma warning disable CA2000 // Disposed with the handler that wraps it.
            InnerHandler = new SocketsHttpHandler { AllowAutoRedirect = false },
#pragma warning restore CA2000
        };

    [LoggerMessage(Level = LogLevel.Information, Message = "No CI provider detected: running the local path.")]
    private static partial void LogNoProvider(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "No CI provider: --provider none.")]
    private static partial void LogForcedLocal(ILogger logger);

    [LoggerMessage(Level = LogLevel.Information, Message = "Several CI providers detected; pass --provider.")]
    private static partial void LogAmbiguous(ILogger logger);

    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "CI provider: {Provider}, event {Event}, repository {Repository}, run {RunId}; API token {ApiToken}, history token {HistoryToken}.")]
    private static partial void LogDetected(
        ILogger logger, string provider, Xping.Core.Runs.RunEvent @event, string repository, string runId, string apiToken, string historyToken);
}

/// <summary>What <see cref="ProviderContextSource"/> found.</summary>
/// <param name="Adapter">The adapter; <see langword="null"/> for a local or ambiguous run.</param>
/// <param name="Context">The context with its capabilities; <see langword="null"/> for a local or ambiguous run.</param>
/// <param name="Secrets">The credentials, already registered with <see cref="Redaction"/>.</param>
/// <param name="Api">The provider API; <see cref="NoProviderApi"/> without a context.</param>
/// <param name="Diagnostics">XPD019 when ambiguous, else the reader's XPD020.</param>
internal sealed record ProviderResolution(
    ICiProviderAdapter? Adapter,
    ProviderContext? Context,
    ProviderSecrets Secrets,
    IProviderApi Api,
    IReadOnlyList<Diagnostic> Diagnostics)
{
    /// <summary>Whether several providers were active with <c>--provider auto</c> (XPD019, exit 2).</summary>
    public bool IsAmbiguous => Diagnostics.Any(d => d.Code == DiagnosticCodes.ProviderAmbiguous);
}
