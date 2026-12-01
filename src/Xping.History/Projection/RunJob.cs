// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.History.Projection;

/// <summary>
/// The job fields sessions don't carry (Spec 006 §5.1). <c>record</c> fills them from the
/// provider context (Spec 008), backfill from the provider API (Spec 052).
/// </summary>
/// <param name="JobAttempt">
/// The job-level attempt as a string (GitHub <c>GITHUB_RUN_ATTEMPT</c>, Azure DevOps
/// <c>System.JobAttempt</c>, GitLab <c>CI_JOB_ID</c>); <c>"1"</c> when the provider has none. Never
/// defaulted by the projection.
/// </param>
/// <param name="JobStartedAt">The job's start time from the provider, when known.</param>
/// <param name="RunStartedAt">The run's start time from the provider, when known.</param>
public sealed record RunJob(string JobAttempt, DateTimeOffset? JobStartedAt, DateTimeOffset? RunStartedAt);
