// SPDX-License-Identifier: MIT
// Copyright (c) Xping
//
// Copied from xping-dev/dashboard@f250a6e src/Core/Xping.Application/Core/Services/VcsIntegration/VcsCallResult.cs
// (relicensed under MIT; see docs/specs/migration-plan.md, Q1).

namespace Xping.Providers.Comments;

/// <summary>How a provider call failed; the publisher maps each kind to an outcome.</summary>
public enum VcsFailureKind
{
    /// <summary>401: the credential is no good.</summary>
    Unauthorized,

    /// <summary>403 that is not a rate limit: the credential is good, but refused this resource.</summary>
    Forbidden,

    /// <summary>404.</summary>
    NotFound,

    /// <summary>429, or a provider's own rate-limit shape.</summary>
    RateLimited,

    /// <summary>5xx, timeout, socket.</summary>
    Transient,

    /// <summary>400 or 422: the provider refused the body.</summary>
    InvalidBody,

    /// <summary>Anything else, a redirect included.</summary>
    Unexpected
}

/// <summary>How a provider call failed. Never holds a token or a response body.</summary>
/// <param name="Kind">The kind.</param>
/// <param name="Message">The step and the HTTP status, for a person.</param>
/// <param name="HttpStatus">The HTTP status, when the provider answered.</param>
/// <param name="RetryAfter">How long the provider asked to wait, for a rate limit.</param>
public sealed record VcsCallFailure(VcsFailureKind Kind, string Message, int? HttpStatus, TimeSpan? RetryAfter);

/// <summary>
/// The outcome of a provider call. A value, never an exception, and not <c>Result&lt;T&gt;</c>: the
/// publisher branches on the failure kind and the retry-after value, which an <c>Error</c> cannot carry.
/// </summary>
/// <typeparam name="T">What the call returns.</typeparam>
/// <param name="Value">What the call returned; default on failure.</param>
/// <param name="Failure">How it failed; <see langword="null"/> on success.</param>
public sealed record VcsCallResult<T>(T? Value, VcsCallFailure? Failure)
{
    /// <summary>Whether the call succeeded.</summary>
    public bool IsSuccess => Failure is null;

    /// <summary>A success.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The result.</returns>
#pragma warning disable CA1000 // A factory on the generic type reads best at the call sites.
    public static VcsCallResult<T> Success(T value) => new(value, null);

    /// <summary>A failure.</summary>
    /// <param name="failure">How it failed.</param>
    /// <returns>The result.</returns>
    public static VcsCallResult<T> Fail(VcsCallFailure failure) => new(default, failure);
#pragma warning restore CA1000
}

/// <inheritdoc cref="VcsCallResult{T}"/>
/// <param name="Failure">How it failed; <see langword="null"/> on success.</param>
public sealed record VcsCallResult(VcsCallFailure? Failure)
{
    /// <summary>Whether the call succeeded.</summary>
    public bool IsSuccess => Failure is null;

    /// <summary>A success.</summary>
    public static VcsCallResult Success { get; } = new((VcsCallFailure?)null);

    /// <summary>A failure.</summary>
    /// <param name="failure">How it failed.</param>
    /// <returns>The result.</returns>
    public static VcsCallResult Fail(VcsCallFailure failure) => new(failure);
}
