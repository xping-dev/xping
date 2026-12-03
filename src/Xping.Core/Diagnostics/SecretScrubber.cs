// SPDX-License-Identifier: MIT
// Copyright (c) Xping
//
// The header, form-field, JSON-member and strict JWT patterns were copied from
// xping-dev/sdk-dotnet@0a1a6e5 src/Xping.Cli/Auth/Redaction.cs; the rest are Spec 006 §5.3's.
// docs/reference/history.md lists every pattern in the order applied: keep it in step.

using System.Collections.Immutable;
using System.Text.RegularExpressions;

namespace Xping.Core.Diagnostics;

/// <summary>
/// Replaces secrets in text with <see cref="Placeholder"/> (Spec 007 §12): a fixed set of known
/// values, then the built-in patterns. Immutable, so the same instance gives the same text
/// whatever else the process learns later. The one pattern list in the repository.
/// </summary>
public sealed partial class SecretScrubber
{
    /// <summary>The text that replaces a secret.</summary>
    public const string Placeholder = "<secret>";

    /// <summary>
    /// The shortest value registered as a secret. A short "secret" would be scrubbed from ordinary
    /// words and make every message unreadable, and no token or key Xping handles is that short.
    /// </summary>
    public const int MinimumSecretLength = 8;

    // Longest first: a shorter secret inside a longer one would otherwise leave the rest behind.
    private readonly ImmutableArray<string> _secrets;
    private readonly bool _longRuns;

    /// <summary>Creates a scrubber for <paramref name="secrets"/> and the built-in patterns.</summary>
    /// <param name="secrets">Known secret values. Values shorter than <see cref="MinimumSecretLength"/> are ignored.</param>
    /// <param name="longRuns">
    /// Whether to also replace long base64-like runs. Only for failure excerpts: in a diagnostic or
    /// on stderr the same row would hide runner paths and commit SHAs, which the reader needs.
    /// </param>
    public SecretScrubber(IEnumerable<string> secrets, bool longRuns = false)
    {
        ArgumentNullException.ThrowIfNull(secrets);
        _longRuns = longRuns;
        _secrets =
        [
            .. secrets
                .Where(secret => secret is { Length: >= MinimumSecretLength })
                .Distinct(StringComparer.Ordinal)
                .OrderByDescending(secret => secret.Length)
                .ThenBy(secret => secret, StringComparer.Ordinal),
        ];
    }

    /// <summary>A scrubber with no known secrets: the built-in patterns only.</summary>
    public static SecretScrubber PatternsOnly { get; } = new([]);

    /// <summary>
    /// The scrubber for history failure excerpts (Spec 006 §5.3): no known secrets, and every
    /// pattern including long base64-like runs.
    /// </summary>
    public static SecretScrubber FailureExcerpts { get; } = new([], longRuns: true);

    /// <summary>The known secret values, longest first.</summary>
    public IReadOnlyList<string> Secrets => _secrets;

    /// <summary>
    /// Returns <paramref name="text"/> with every known secret and every pattern match replaced by
    /// <see cref="Placeholder"/>; for a header, form field or JSON member, only the value.
    /// </summary>
    /// <param name="text">The text to scrub.</param>
    /// <returns>The scrubbed text; empty for null.</returns>
    public string Scrub(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;

        // Known values first: the patterns below would otherwise cut a known value in half and
        // leave the rest of it behind.
        foreach (string secret in _secrets)
            text = text.Replace(secret, Placeholder, StringComparison.Ordinal);

        text = PemKey().Replace(text, Placeholder);
        text = UrlCredentials().Replace(text, "://" + Placeholder + "@");
        text = HeaderValue().Replace(text, "${name}" + Placeholder);

        // Before key=value, which would otherwise mask only the word "Bearer" after "token:".
        text = AuthorizationScheme().Replace(text, Placeholder);
        text = KeyValue().Replace(text, "${name}" + Placeholder);
        text = FormField().Replace(text, "${name}" + Placeholder);
        text = JsonMember().Replace(text, "${name}" + Placeholder);
        text = GitHubToken().Replace(text, Placeholder);
        text = GitLabToken().Replace(text, Placeholder);
        text = AwsAccessKey().Replace(text, Placeholder);
        text = Jwt().Replace(text, Placeholder);
        text = LooseJwt().Replace(text, Placeholder);
        text = SlackToken().Replace(text, Placeholder);
        if (_longRuns)
            text = LongBase64().Replace(text, Placeholder);

        return text;
    }

    // The value runs to the end of the line: "Bearer <token>" carries a space.
    [GeneratedRegex(
        @"(?<name>\b(?:Authorization|X-API-Key)\s*:\s*)[^\r\n]+",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HeaderValue();

    // The look-behind keeps "code=" from matching the tail of "error_code=": the underscore is a
    // word character, so that is not a field named "code". Names that are secrets in their own
    // right ("access_token") are listed in full for the same reason.
    [GeneratedRegex(
        @"(?<name>(?<![A-Za-z0-9_])(?:code|refresh_token|access_token|id_token|device_code|code_verifier|client_secret|token|state)=)[^&\s]+",
        RegexOptions.CultureInvariant)]
    private static partial Regex FormField();

    // A token response body, or a stored credential record, quoted in a message.
    [GeneratedRegex(
        @"(?<name>""(?:code|refresh_token|access_token|id_token|device_code|code_verifier|client_secret|token|state|refreshToken|accessToken|idToken|deviceCode|codeVerifier|clientSecret)""\s*:\s*"")(?:[^""\\]|\\.)*",
        RegexOptions.CultureInvariant)]
    private static partial Regex JsonMember();

    // Header and payload are Base64URL JSON objects, so both start "eyJ". Requiring that keeps
    // dotted .NET type names in a --verbose stack trace intact.
    [GeneratedRegex(
        @"eyJ[A-Za-z0-9_-]*\.eyJ[A-Za-z0-9_-]*\.[A-Za-z0-9_-]+",
        RegexOptions.CultureInvariant)]
    private static partial Regex Jwt();

    // Up to the matching END line, or the end of the text when the message was cut inside the key.
    [GeneratedRegex(
        @"-----BEGIN (?<kind>[A-Z ]*)PRIVATE KEY-----.*?(?:-----END \k<kind>PRIVATE KEY-----|\z)",
        RegexOptions.CultureInvariant | RegexOptions.Singleline)]
    private static partial Regex PemKey();

    [GeneratedRegex(@"://[^/\s:@]+:[^/\s@]+@", RegexOptions.CultureInvariant)]
    private static partial Regex UrlCredentials();

    [GeneratedRegex(@"\b(?:bearer|basic)\s+[A-Za-z0-9._~+/=-]{8,}", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex AuthorizationScheme();

    // Unanchored, so DB_PASSWORD, access_token and camelCase names such as dbPassword match at the
    // keyword and keep their prefix. No prefix loop in the pattern: one backtracks quadratically
    // over a long word run (a base64 payload in a message) and changes nothing that is masked.
    [GeneratedRegex(
        @"(?<name>(?:password|passwd|pwd|secret|token|api[_-]?key|access[_-]?key|accountkey|client[_-]?secret|sig|sharedaccesskey)\s*[=:]\s*)(?:""[^""]*""|'[^']*'|[^\s;,&]+)",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex KeyValue();

    [GeneratedRegex(@"\bgh[pousr]_[A-Za-z0-9]{36,}\b|\bgithub_pat_[A-Za-z0-9_]{20,}", RegexOptions.CultureInvariant)]
    private static partial Regex GitHubToken();

    [GeneratedRegex(@"\bgl[a-z]{1,6}-[A-Za-z0-9_-]{20,}", RegexOptions.CultureInvariant)]
    private static partial Regex GitLabToken();

    [GeneratedRegex(@"\b(?:AKIA|ASIA)[A-Z0-9]{16}\b", RegexOptions.CultureInvariant)]
    private static partial Regex AwsAccessKey();

    // Spec 006's form: the payload need not start "eyJ", but each part has at least five characters.
    [GeneratedRegex(@"\beyJ[A-Za-z0-9_-]{5,}\.[A-Za-z0-9_-]{5,}\.[A-Za-z0-9_-]*", RegexOptions.CultureInvariant)]
    private static partial Regex LooseJwt();

    [GeneratedRegex(@"\bxox[abprs]-[A-Za-z0-9-]{10,}", RegexOptions.CultureInvariant)]
    private static partial Regex SlackToken();

    // Azure storage keys and SAS signatures.
    [GeneratedRegex(@"[A-Za-z0-9+/_-]{40,}={0,2}", RegexOptions.CultureInvariant)]
    private static partial Regex LongBase64();
}
