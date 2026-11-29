// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Session.Models.Executions;

/// <summary>
/// Which run of a test in one job an execution is (Spec 001 §3.6). A CI-level re-run is not an
/// attempt: it is a new job, recorded in <see cref="Runs.RunContext.RunAttempt"/>.
/// </summary>
public sealed record Attempt
{
    /// <summary>The first attempt of a test that ran once.</summary>
    public static Attempt Initial { get; } = new() { Number = 1, Origin = AttemptOrigin.Initial };

    /// <summary>This test's runs in this job, counting from 1.</summary>
    public required int Number { get; init; }

    /// <summary>What started this run.</summary>
    public required AttemptOrigin Origin { get; init; }

    /// <summary>The retry attribute's name, when the framework gives one.</summary>
    public string? RetryAttribute { get; init; }
}

/// <summary>What started a test run.</summary>
public enum AttemptOrigin
{
    /// <summary>The test's first run in the job.</summary>
    Initial,

    /// <summary>
    /// A retry by the test framework or a retry attribute. The session's producer says who saw it.
    /// </summary>
    FrameworkRetry,

    /// <summary>
    /// A re-run by <c>xping capture</c>. The failed tests always ran apart from the rest, so a pass
    /// here can be called order-dependent.
    /// </summary>
    XpingRerun,
}
