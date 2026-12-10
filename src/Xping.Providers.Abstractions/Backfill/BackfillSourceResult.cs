// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Providers.Backfill;

/// <summary>What <see cref="ICiProviderAdapter.CreateBackfillSource"/> gave (Spec 052 §7.1).</summary>
/// <param name="Source">The source; <see langword="null"/> unless <paramref name="Reason"/> is <see cref="BackfillUnavailableReason.Available"/>.</param>
/// <param name="Reason">Why there is no source (XPD079), or <see cref="BackfillUnavailableReason.Available"/>.</param>
public sealed record BackfillSourceResult(IBackfillSource? Source, BackfillUnavailableReason Reason)
{
    /// <summary>The provider's source isn't built yet.</summary>
    public static BackfillSourceResult NotBuilt { get; } = new(null, BackfillUnavailableReason.NotBuilt);

    /// <summary>A source.</summary>
    /// <param name="source">The source.</param>
    /// <returns>The result.</returns>
    public static BackfillSourceResult Available(IBackfillSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return new(source, BackfillUnavailableReason.Available);
    }

    /// <summary>No source, and why.</summary>
    /// <param name="reason">Anything but <see cref="BackfillUnavailableReason.Available"/>.</param>
    /// <returns>The result.</returns>
    public static BackfillSourceResult Unavailable(BackfillUnavailableReason reason) =>
        reason == BackfillUnavailableReason.Available
            ? throw new ArgumentOutOfRangeException(nameof(reason), reason, "An unavailable source needs a reason.")
            : new(null, reason);
}

/// <summary>Why a provider has no backfill source (XPD079).</summary>
public enum BackfillUnavailableReason
{
    /// <summary>There is a source.</summary>
    Available,

    /// <summary>The provider's source spec hasn't landed.</summary>
    NotBuilt,

    /// <summary>The job has no API token.</summary>
    NoToken,

    /// <summary>The context names a repository the source can't list (missing or malformed).</summary>
    UnsupportedRepository,

    /// <summary>A source option was given that this provider doesn't take (Spec 052 §3).</summary>
    OptionNotSupported,
}

/// <summary>
/// The source options of Spec 052 §3, parsed by the CLI (Spec 055 §3.1). A source that takes none
/// returns <see cref="BackfillUnavailableReason.OptionNotSupported"/> unless <see cref="IsEmpty"/>.
/// </summary>
/// <param name="Artifacts">The <c>--artifact</c> rules.</param>
/// <param name="Workflows">The <c>--workflow</c> files.</param>
public sealed record BackfillSourceOptions(IReadOnlyList<BackfillArtifactRule> Artifacts, IReadOnlyList<string> Workflows)
{
    /// <summary>No option.</summary>
    public static BackfillSourceOptions None { get; } = new([], []);

    /// <summary>Whether no option was given.</summary>
    public bool IsEmpty => Artifacts.Count == 0 && Workflows.Count == 0;
}

/// <summary>
/// One <c>--artifact &lt;name&gt;[=&lt;workflow&gt;:&lt;job&gt;[:&lt;leg&gt;]]</c> (Spec 055 §5.1): which job an
/// artifact's results belong to, or, with no job, an artifact read for session files only.
/// </summary>
/// <param name="Name">The artifact name.</param>
/// <param name="WorkflowFile">The workflow file; <see langword="null"/> with <paramref name="JobId"/>.</param>
/// <param name="JobId">The job id; <see langword="null"/>: session files only.</param>
/// <param name="Leg">The <c>--env</c> leg, when the job has one.</param>
public sealed record BackfillArtifactRule(string Name, string? WorkflowFile, string? JobId, string? Leg);
