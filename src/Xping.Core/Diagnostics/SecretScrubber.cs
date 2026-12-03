// SPDX-License-Identifier: MIT
// Copyright (c) Xping
//
// The patterns were copied from xping-dev/sdk-dotnet@0a1a6e5 src/Xping.Cli/Auth/Redaction.cs.
// TODO(spec): Spec 007 phase 2 merges Spec 006's SecretRedaction patterns here; Spec 008 adds the
// CI token shapes (ghp_/ghs_/github_pat_, glpat-).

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

    /// <summary>Creates a scrubber for <paramref name="secrets"/> and the built-in patterns.</summary>
    /// <param name="secrets">Known secret values. Values shorter than <see cref="MinimumSecretLength"/> are ignored.</param>
    public SecretScrubber(IEnumerable<string> secrets)
    {
        ArgumentNullException.ThrowIfNull(secrets);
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

        text = HeaderValue().Replace(text, "${name}" + Placeholder);
        text = FormField().Replace(text, "${name}" + Placeholder);
        text = JsonMember().Replace(text, "${name}" + Placeholder);
        text = Jwt().Replace(text, Placeholder);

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
}
