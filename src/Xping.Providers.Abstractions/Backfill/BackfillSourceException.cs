// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Providers.Backfill;

/// <summary>A failure that stops the backfill walk (Spec 052 §5.3, §7.2).</summary>
public sealed class BackfillSourceException : Exception
{
    /// <summary>Initializes a new instance, as <see cref="BackfillSourceFailure.Unreachable"/>.</summary>
    public BackfillSourceException()
    {
    }

    /// <summary>Initializes a new instance with a message, as <see cref="BackfillSourceFailure.Unreachable"/>.</summary>
    /// <param name="message">What failed; never a token or a body.</param>
    public BackfillSourceException(string message)
        : base(message)
    {
    }

    /// <summary>Initializes a new instance with a message and a cause, as <see cref="BackfillSourceFailure.Unreachable"/>.</summary>
    /// <param name="message">What failed; never a token or a body.</param>
    /// <param name="innerException">The cause.</param>
    public BackfillSourceException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>Initializes a new instance.</summary>
    /// <param name="failure">Why the walk stops.</param>
    /// <param name="message">What failed; never a token or a body.</param>
    /// <param name="retryAt">For <see cref="BackfillSourceFailure.RateLimited"/>: the provider's reset time.</param>
    public BackfillSourceException(BackfillSourceFailure failure, string message, DateTimeOffset? retryAt = null)
        : base(message)
    {
        Failure = failure;
        RetryAt = retryAt;
    }

    /// <summary>Why the walk stops.</summary>
    public BackfillSourceFailure Failure { get; } = BackfillSourceFailure.Unreachable;

    /// <summary>
    /// <see cref="BackfillSourceFailure.RateLimited"/> only: the provider's reset time, for XPD081;
    /// <see langword="null"/> when it gave none.
    /// </summary>
    public DateTimeOffset? RetryAt { get; }
}

/// <summary>Why a source stopped the walk.</summary>
public enum BackfillSourceFailure
{
    /// <summary>The provider's rate limit, still there after the one retry or resetting in more than 60 s.</summary>
    RateLimited,

    /// <summary>The provider couldn't be reached or answered with an error a listing can't go on from.</summary>
    Unreachable,

    /// <summary>The token was refused.</summary>
    Denied,
}
