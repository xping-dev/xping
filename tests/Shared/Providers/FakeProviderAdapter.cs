// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;
using Xping.Core.Runs;
using Xping.Providers;
using Xping.Providers.Backfill;
using Xping.Providers.Comments;
using Xping.Providers.Environment;
using Xping.Providers.Summary;

using SessionCiProvider = Xping.Session.Models.Runs.CiProvider;

namespace Xping.Testing.Providers;

/// <summary>
/// An adapter that returns a context and API a test chose (Spec 008 §13). Active when
/// <see cref="MarkerVariable"/> is <c>true</c>, unless <see cref="Active"/> says otherwise.
/// Spec 038's <c>check</c> tests drive the real host with it.
/// </summary>
internal sealed class FakeProviderAdapter(SessionCiProvider provider = SessionCiProvider.GitHub) : ICiProviderAdapter
{
    public SessionCiProvider Provider { get; } = provider;

    /// <summary>The marker variable; defaults to <c>FAKE_CI_&lt;provider&gt;</c>.</summary>
    public string MarkerVariable { get; init; } = "FAKE_CI_" + provider.ToString().ToUpperInvariant();

    /// <summary>Overrides the marker check when set.</summary>
    public bool? Active { get; init; }

    /// <summary>The context <see cref="ReadContext"/> returns.</summary>
    public ProviderContext Context { get; init; } = new() { Provider = provider, Event = RunEvent.Push };

    /// <summary>The diagnostics <see cref="ReadContext"/> returns with it.</summary>
    public IReadOnlyList<Diagnostic> Diagnostics { get; init; } = [];

    public ProviderSecrets Secrets { get; init; } = ProviderSecrets.None;

    public IProviderApi Api { get; init; } = NoProviderApi.Instance;

    /// <summary>How many times <see cref="ReadContext"/> ran.</summary>
    public int Reads { get; private set; }

    public bool IsActive(IEnvironmentVariableProvider env) =>
        Active ?? string.Equals(env.GetVariable(MarkerVariable), "true", StringComparison.OrdinalIgnoreCase);

    public ProviderContextRead ReadContext(IEnvironmentVariableProvider env)
    {
        Reads++;
        return new ProviderContextRead(Context with { Provider = Provider }, Diagnostics);
    }

    public ProviderSecrets ReadSecrets(IEnvironmentVariableProvider env) => Secrets;

    public IProviderApi CreateApi(ProviderContext context, ProviderSecrets secrets, HttpClient http) => Api;

    /// <summary>The client <see cref="CreateCommentClient"/> returns.</summary>
    public IVcsProvider? CommentClient { get; init; }

    public IVcsProvider CreateCommentClient(HttpClient http, TimeProvider time) =>
        CommentClient ?? throw new InvalidOperationException("The test set no comment client.");

    /// <summary>The target <see cref="ReadSummaryTarget"/> returns.</summary>
    public SummaryTarget SummaryTarget { get; init; } = new NoSummaryTarget("FAKE_SUMMARY", SummaryVariableProblem.Unset);

    public SummaryTarget ReadSummaryTarget(IEnvironmentVariableProvider env, int processId) => SummaryTarget;

    /// <summary>The result <see cref="HistoryRemote"/> returns; no remote by default.</summary>
    public HistoryRemoteResult HistoryRemoteResult { get; init; } = HistoryRemoteResult.Unavailable("the fake adapter has no history remote");

    public HistoryRemoteResult HistoryRemote(ProviderContext context, ProviderSecrets secrets) => HistoryRemoteResult;

    /// <summary>The result <see cref="CreateBackfillSource"/> returns; not built by default.</summary>
    public BackfillSourceResult BackfillSourceResult { get; init; } = BackfillSourceResult.NotBuilt;

    /// <summary>The options each <see cref="CreateBackfillSource"/> call was given, in order.</summary>
    public List<BackfillSourceOptions> BackfillRequests { get; } = [];

    public BackfillSourceResult CreateBackfillSource(
        ProviderContext context, ProviderSecrets secrets, HttpClient http, TimeProvider time, BackfillSourceOptions options)
    {
        BackfillRequests.Add(options);
        return BackfillSourceResult;
    }
}
