// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.RegularExpressions;

namespace Xping.History.Projection;

/// <summary>
/// The built-in secret patterns of Spec 006 §5.3, documented in <c>docs/reference/history.md</c>.
/// Best effort: it can't know the CI's own masked values, which is why the excerpt is opt-in.
/// </summary>
public static partial class SecretRedaction
{
    /// <summary>What replaces a secret.</summary>
    public const string Placeholder = "<secret>";

    /// <summary>Replaces every match of the built-in patterns, in the spec's order.</summary>
    /// <param name="text">The raw text.</param>
    /// <returns>The text with each secret replaced by <see cref="Placeholder"/>.</returns>
    public static string Redact(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        text = PemKey().Replace(text, Placeholder);
        text = UrlCredentials().Replace(text, "://" + Placeholder + "@");

        // Before key=value, which would otherwise mask only the word "Bearer" after "token:".
        text = AuthorizationScheme().Replace(text, Placeholder);
        text = KeyValue().Replace(text, "${name}" + Placeholder);

        text = GitHubToken().Replace(text, Placeholder);
        text = GitLabToken().Replace(text, Placeholder);
        text = AwsAccessKey().Replace(text, Placeholder);
        text = Jwt().Replace(text, Placeholder);
        text = SlackToken().Replace(text, Placeholder);
        text = LongBase64().Replace(text, Placeholder);
        return text;
    }

    // Up to the matching END line, or the end of the text when the message was cut inside the key.
    [GeneratedRegex(@"-----BEGIN (?<kind>[A-Z ]*)PRIVATE KEY-----.*?(?:-----END \k<kind>PRIVATE KEY-----|\z)", RegexOptions.CultureInvariant | RegexOptions.Singleline)]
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

    [GeneratedRegex(@"\beyJ[A-Za-z0-9_-]{5,}\.[A-Za-z0-9_-]{5,}\.[A-Za-z0-9_-]*", RegexOptions.CultureInvariant)]
    private static partial Regex Jwt();

    [GeneratedRegex(@"\bxox[abprs]-[A-Za-z0-9-]{10,}", RegexOptions.CultureInvariant)]
    private static partial Regex SlackToken();

    // Azure storage keys and SAS signatures.
    [GeneratedRegex(@"[A-Za-z0-9+/_-]{40,}={0,2}", RegexOptions.CultureInvariant)]
    private static partial Regex LongBase64();
}
