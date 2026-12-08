// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json.Serialization;
using Xping.Session.Models.Environments;
using Xping.Session.Models.Executions;
using Xping.Session.Models.Runs;

namespace Xping.Session.Models;

/// <summary>
/// One producer's record of one test run: one input file, one SDK run, or one <c>xping capture</c>
/// attempt (Spec 001 §3.1). Read files through <see cref="Serialization.SessionDocument"/>.
/// </summary>
public sealed record TestSession
{
    /// <summary>
    /// The schema version this session is written as. Always <see cref="SessionSchema.Current"/>:
    /// a session read from a newer minor is the current model, its unknown parts dropped, so it is
    /// written back as the current version.
    /// </summary>
    [JsonPropertyOrder(-1)]
#pragma warning disable CA1822 // An instance property, so the serializer writes it.
    public string SchemaVersion => SessionSchema.Current;
#pragma warning restore CA1822

    /// <summary>What wrote the session.</summary>
    public required SessionProducer Producer { get; init; }

    /// <summary>The session's id. Never empty.</summary>
    public required Guid SessionId { get; init; }

    /// <summary>When the run started, in UTC. Absent when the input doesn't say; never the import time.</summary>
    public DateTime? StartedAt { get; init; }

    /// <summary>When the run ended, in UTC.</summary>
    public DateTime? EndedAt { get; init; }

    /// <summary>Whether the run finished or stopped early.</summary>
    public required TestSessionState State { get; init; }

    /// <summary>Where the session came from in CI. Absent for local runs.</summary>
    public RunContext? Run { get; init; }

    /// <summary>
    /// The environment the run belongs to. Every importer sets it, and the SDK always writes it,
    /// host-only outside CI (Spec 061 §4). Optional for other producers.
    /// </summary>
    public SessionEnvironment? Environment { get; init; }

    /// <summary>The executions, one per attempt of each test. May be empty.</summary>
    public required IReadOnlyList<TestExecution> Executions { get; init; }
}
