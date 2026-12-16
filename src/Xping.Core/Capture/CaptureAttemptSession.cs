// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Session.Models;
using Xping.Session.Models.Runs;

namespace Xping.Core.Capture;

/// <summary>A re-run attempt's sessions (Spec 080 §4.7). Pure.</summary>
public static class CaptureAttemptSession
{
    /// <summary>The producer name of everything <c>capture</c> writes.</summary>
    public const string ProducerName = "xping-capture";

    /// <summary>
    /// One session per first-run environment that read an execution, so Spec 023 pairs each re-run
    /// with its first run.
    /// </summary>
    /// <param name="evidence">The attempt's evidence.</param>
    /// <param name="producerVersion">The CLI's version.</param>
    /// <param name="newId">Gives each session a new id.</param>
    /// <param name="startedAt">The attempt's first invocation start, UTC.</param>
    /// <param name="endedAt">The attempt's last invocation end, UTC.</param>
    /// <param name="run">The context's run; null without one.</param>
    /// <returns>The sessions, by environment key (ordinal).</returns>
    public static IReadOnlyList<TestSession> Build(
        AttemptEvidence evidence, string producerVersion, Func<Guid> newId, DateTime startedAt, DateTime endedAt, RunContext? run)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        ArgumentNullException.ThrowIfNull(newId);
        return
        [
            .. evidence.Found
                .GroupBy(e => e.Test.EnvironmentKey, StringComparer.Ordinal)
                .OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => new TestSession
                {
                    Producer = new SessionProducer(ProducerName, producerVersion),
                    SessionId = newId(),
                    StartedAt = startedAt,
                    EndedAt = endedAt,
                    State = evidence.Partial ? TestSessionState.Partial : TestSessionState.Complete,
                    Run = run,
                    Environment = g.First().Test.Environment,
                    Executions =
                    [
                        .. g.SelectMany(e => e.Executions)
                            .OrderBy(e => e.Identity.Key, StringComparer.Ordinal)
                            .ThenBy(e => e.Target, StringComparer.Ordinal)
                            .ThenBy(e => e.Identity.Assembly, StringComparer.Ordinal),
                    ],
                }),
        ];
    }
}
