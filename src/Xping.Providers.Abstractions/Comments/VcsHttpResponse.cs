// SPDX-License-Identifier: MIT
// Copyright (c) Xping
//
// Copied from xping-dev/dashboard@f250a6e src/Infrastructure/Xping.Providers/VcsIntegration/Http/VcsHttpResponse.cs
// (relicensed under MIT; see docs/specs/migration-plan.md, Q1).

using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;

namespace Xping.Providers.Comments;

/// <summary>
/// The status-to-failure mapping every client shares. Bodies are never put into a message: they can
/// carry repository content.
/// </summary>
internal static class VcsHttpResponse
{
    /// <summary>
    /// <c>xping/&lt;informational version&gt;</c>: GitHub refuses API requests without a
    /// <c>User-Agent</c>, and every client sends the same one (Spec 035 §9.3).
    /// </summary>
    public static ProductInfoHeaderValue UserAgent { get; } = new("xping", Version());

    /// <summary>
    /// Null for a success status; otherwise the failure, with <paramref name="rateLimit"/> consulted
    /// first so a provider's own rate-limit shape (GitHub's 403) wins over the generic mapping.
    /// </summary>
    /// <remarks>Redirects are not followed (Spec 008 §6), so a <c>3xx</c> is <see cref="VcsFailureKind.Unexpected"/>.</remarks>
    public static VcsCallFailure? Map(
        HttpResponseMessage response, string operation, DateTimeOffset now, VcsCallFailure? rateLimit = null)
    {
        if (response.IsSuccessStatusCode)
            return null;

        if (rateLimit is not null)
            return rateLimit;

        int status = (int)response.StatusCode;
        string message = $"{operation} returned HTTP {status}";

        VcsFailureKind kind = response.StatusCode switch
        {
            HttpStatusCode.Unauthorized => VcsFailureKind.Unauthorized,
            HttpStatusCode.Forbidden => VcsFailureKind.Forbidden,
            HttpStatusCode.NotFound => VcsFailureKind.NotFound,
            HttpStatusCode.TooManyRequests => VcsFailureKind.RateLimited,
            HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity => VcsFailureKind.InvalidBody,
            HttpStatusCode.RequestTimeout => VcsFailureKind.Transient,
            _ when status >= 500 => VcsFailureKind.Transient,
            _ => VcsFailureKind.Unexpected
        };

        TimeSpan? retryAfter = kind == VcsFailureKind.RateLimited ? RetryAfterHeader(response, now) : null;
        return new VcsCallFailure(kind, message, status, retryAfter);
    }

    /// <summary>A transport failure: socket, DNS, timeout. Null for anything else, which the caller rethrows.</summary>
    public static VcsCallFailure? MapException(Exception exception, string operation, CancellationToken callerToken) =>
        exception switch
        {
            OperationCanceledException when callerToken.IsCancellationRequested => null,
            HttpRequestException or TaskCanceledException =>
                new VcsCallFailure(VcsFailureKind.Transient, $"{operation} failed: {exception.GetType().Name}", null, null),
            _ => null
        };

    /// <summary>
    /// A success response whose body isn't the JSON the client expects. Null for anything else,
    /// which the caller rethrows.
    /// </summary>
    public static VcsCallFailure? MapMalformed(Exception exception, string operation) =>
        exception is JsonException or KeyNotFoundException or InvalidOperationException or FormatException
            ? new VcsCallFailure(VcsFailureKind.Unexpected, $"{operation}: the provider answered with an unexpected body", null, null)
            : null;

    /// <summary>The <c>Retry-After</c> header as a delay, whether given in seconds or as a date.</summary>
    public static TimeSpan? RetryAfterHeader(HttpResponseMessage response, DateTimeOffset now)
    {
        if (response.Headers.RetryAfter is not { } retryAfter)
            return null;

        if (retryAfter.Delta is { } delta)
            return delta;

        if (retryAfter.Date is { } date)
        {
            TimeSpan wait = date - now;
            return wait > TimeSpan.Zero ? wait : TimeSpan.Zero;
        }

        return null;
    }

    private static string Version()
    {
        string? version = typeof(VcsHttpResponse).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        return string.IsNullOrEmpty(version) ? "0.0.0" : version;
    }
}
