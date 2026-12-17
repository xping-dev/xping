// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text.Json;
using Xping.Providers.Comments;

namespace Xping.Providers;

/// <summary>
/// The requests of one <see cref="IProviderApi"/> (Spec 047 §7): one retry, one time limit for all of
/// them, a size cap, and a failure that names no body and no token. Shared by GitHub and Azure DevOps.
/// </summary>
/// <param name="http">The client; it follows no redirect.</param>
/// <param name="time">The clock.</param>
/// <param name="request">Builds a <c>GET</c> with the provider's headers and token.</param>
/// <param name="providerFailure">
/// A failure only this provider answers with (its rate limit, its sign-in page), whatever the status;
/// <see langword="null"/> leaves it to <see cref="VcsHttpResponse.Map"/>.
/// </param>
internal sealed class LookupRequests(
    HttpClient http,
    TimeProvider time,
    Func<Uri, HttpRequestMessage> request,
    Func<HttpResponseMessage, string, DateTimeOffset, CancellationToken, Task<VcsCallFailure?>> providerFailure)
{
    /// <summary>The time all lookups of one instance get, from the first one's start.</summary>
    public static readonly TimeSpan Budget = TimeSpan.FromSeconds(30);

    /// <summary>The largest response body read.</summary>
    public const int MaxResponseBytes = 8 * 1024 * 1024;

    /// <summary>A response that isn't what the provider documents.</summary>
    public static readonly Failure UnexpectedResponse = new(VcsFailureKind.Unexpected, null, "unexpected response");

    private static readonly TimeSpan BodyTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan DefaultRetryWait = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan MaxRetryWait = TimeSpan.FromSeconds(10);
    private static readonly Failure TimeLimit = new(VcsFailureKind.Transient, null, "lookup time limit");

    private long? _started;

    /// <summary>Starts the time limit, once.</summary>
    public void Start() => _started ??= time.GetTimestamp();

    /// <summary>
    /// One <c>GET</c>, read with <paramref name="read"/>; a <see langword="null"/> from it is an unexpected
    /// response. One retry on a rate limit, a 5xx or no answer, as the comment client's calls (Spec 035 §9.3).
    /// </summary>
    public async Task<(T? Value, Failure? Failure)> GetAsync<T>(Uri address, Func<JsonElement, T?> read, CancellationToken ct)
        where T : class
    {
        TimeSpan left = Budget - time.GetElapsedTime(_started!.Value);
        if (left <= TimeSpan.Zero)
            return (null, TimeLimit);

        using var deadline = new CancellationTokenSource(left, time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, deadline.Token);
        try
        {
            (T? value, Failure? failure) = await SendAsync(address, read, linked.Token).ConfigureAwait(false);
            if (failure is not { Kind: VcsFailureKind.RateLimited or VcsFailureKind.Transient })
                return (value, failure);

            TimeSpan wait = failure.RetryAfter ?? DefaultRetryWait;
            if (wait > MaxRetryWait)
                return (null, failure);

            if (wait > TimeSpan.Zero)
                await Task.Delay(wait, time, linked.Token).ConfigureAwait(false);
            return await SendAsync(address, read, linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            // The deadline's own cancellation, never the caller's, which propagates.
            return (null, TimeLimit);
        }
    }

    private async Task<(T? Value, Failure? Failure)> SendAsync<T>(Uri address, Func<JsonElement, T?> read, CancellationToken ct)
        where T : class
    {
        try
        {
            using HttpRequestMessage message = request(address);
            using HttpResponseMessage response = await http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);

            // The client's timeout ends with the headers, so the body gets its own.
            using var slow = new CancellationTokenSource(BodyTimeout, time);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, slow.Token);
            await response.Content.LoadIntoBufferAsync(MaxResponseBytes, linked.Token).ConfigureAwait(false);

            DateTimeOffset now = time.GetUtcNow();
            string operation = address.AbsolutePath;
            VcsCallFailure? own = await providerFailure(response, operation, now, ct).ConfigureAwait(false);
            if ((own ?? VcsHttpResponse.Map(response, operation, now)) is { } failure)
                return (null, FailureOf(failure));

            using JsonDocument json = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false));
            return read(json.RootElement) is { } value ? (value, null) : (null, UnexpectedResponse);
        }
        catch (HttpRequestException ex) when (ex.HttpRequestError == HttpRequestError.ConfigurationLimitExceeded)
        {
            return (null, Reason("response too large"));
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException
            || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            return (null, new Failure(VcsFailureKind.Transient, null, "the provider didn't answer"));
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            // InvalidOperationException: a string with a lone surrogate.
            return (null, UnexpectedResponse);
        }
    }

    /// <summary>A branch name from a response: no tag, no control character, under 256 characters.</summary>
    public static string? BranchName(string? value)
    {
        string? branch = ProviderEnvironment.BranchOf(value);
        return branch is { Length: < 256 } && !branch.Any(char.IsControl) ? branch : null;
    }

    /// <summary>A timestamp from a response, in UTC: ISO 8601 with an offset, since without one the time would depend on this machine's zone.</summary>
    public static (DateTimeOffset? Value, Failure? Failure) Time(string? value) =>
        value is not null
            && (value.EndsWith('Z') || (value.Length > 6 && value[^6] is '+' or '-'))
            && DateTimeOffset.TryParseExact(
                value, "yyyy-MM-dd'T'HH:mm:ss.FFFFFFFK", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out DateTimeOffset time)
            ? (time, null)
            : (null, UnexpectedResponse);

    private static Failure FailureOf(VcsCallFailure failure) => new(
        failure.Kind,
        failure.HttpStatus,
        failure.Kind switch
        {
            VcsFailureKind.Unauthorized when failure.HttpStatus is >= 200 and < 300 => "the token was refused",
            VcsFailureKind.Unauthorized => "unauthorized",
            VcsFailureKind.Forbidden => "forbidden",
            VcsFailureKind.NotFound => "not found",
            VcsFailureKind.RateLimited => "rate limited",
            VcsFailureKind.Transient => "the provider didn't answer",
            _ when failure.HttpStatus is >= 300 and < 400 => "unexpected redirect",
            _ => "unexpected response",
        },
        failure.RetryAfter);

    /// <summary>A failure without an HTTP status.</summary>
    public static Failure Reason(string reason) => new(VcsFailureKind.Unexpected, null, reason);

    /// <summary>A lookup that found none of its fields, each for the same reason.</summary>
    public static ApiLookup<T> Failed<T>(string[] fields, string reason) =>
        new(default, ApiLookupStatus.Failed, [.. fields.Select(field => new LookupGap(field, null, reason, null))]);

    /// <summary>Why a call gave nothing.</summary>
    /// <param name="Kind">The kind.</param>
    /// <param name="Status">The HTTP status, when the provider answered.</param>
    /// <param name="Reason">Why, for a person.</param>
    /// <param name="RetryAfter">How long the provider asks to wait.</param>
    public sealed record Failure(VcsFailureKind Kind, int? Status, string Reason, TimeSpan? RetryAfter = null);
}
