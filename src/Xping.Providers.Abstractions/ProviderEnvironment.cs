// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using Xping.Core.Diagnostics;
using Xping.Providers.Environment;
using Xping.Session.Models.Runs;

namespace Xping.Providers;

/// <summary>
/// What the three provider readers share (§4, §4.4): reading and shape-checking values, and
/// collecting the ones that were missing or malformed into one XPD020. Holds no provider's variable
/// names: those live in the provider projects.
/// </summary>
/// <param name="variables">The environment.</param>
internal sealed class ProviderEnvironment(IEnvironmentVariableProvider variables)
{
    private const string HeadsPrefix = "refs/heads/";

    private readonly List<string> _incomplete = [];

    /// <summary>The environment, for callers that pass it on (<c>RunCapture</c>).</summary>
    public IEnvironmentVariableProvider Variables { get; } = variables;

    /// <summary>A variable's value, trimmed; <see langword="null"/> when unset or blank. Never reported.</summary>
    public string? Text(string variable) => Trimmed(Variables.GetVariable(variable));

    /// <summary>A variable that the runner always sets for this run; reported when missing.</summary>
    public string? Required(string variable) => Text(variable) ?? Incomplete(variable);

    /// <summary>Whether a variable is <c>true</c>, ignoring case.</summary>
    public bool IsTrue(string variable) => string.Equals(Text(variable), "true", StringComparison.OrdinalIgnoreCase);

    /// <summary>An absolute <c>http(s)</c> URL; reported when missing or malformed.</summary>
    public Uri? Url(string variable) => Checked(variable, required: true, HttpUrl);

    /// <summary>A commit SHA; reported when malformed, and when missing if <paramref name="required"/>.</summary>
    public string? Sha(string variable, bool required = true) => Checked(variable, required, ShaOf);

    /// <summary>A positive integer; reported when malformed, and when missing if <paramref name="required"/>.</summary>
    public int? Number(string variable, bool required = true) => Checked(variable, required, PositiveNumber);

    /// <summary>A timestamp in UTC; reported when malformed, and when missing if <paramref name="required"/>.</summary>
    public DateTimeOffset? Time(string variable, bool required = true) => Checked(variable, required, TimeOf);

    /// <summary>A GUID, in its canonical lowercase form; reported when malformed, and when missing if <paramref name="required"/>.</summary>
    public string? Guid(string variable, bool required = true) =>
        Checked(variable, required, value => System.Guid.TryParse(value, out Guid guid) ? guid.ToString("D") : null);

    /// <summary>A branch name from a variable: <c>refs/heads/</c> stripped, any other ref (a tag) <see langword="null"/>.</summary>
    public string? Branch(string variable) => BranchOf(Text(variable));

    /// <summary>The run id and attempt, through <see cref="RunCapture"/>; malformed values reported.</summary>
    /// <param name="provider">The provider.</param>
    /// <param name="attemptVariable">The variable <see cref="RunCapture"/> reads the attempt from, to report it when malformed.</param>
    public RunContext Run(CiProvider provider, string? attemptVariable = null)
    {
        RunContext run = RunCapture.Capture(provider, Variables.GetVariable)!;
        if (run.RunId is null)
            Incomplete(RunCapture.RunIdVariable(provider));
        if (attemptVariable is not null && run.RunAttempt is null)
            Incomplete(attemptVariable);
        return run;
    }

    /// <summary>Lists a variable or event field as missing or malformed.</summary>
    /// <returns><see langword="null"/>, so a read can end with <c>?? Incomplete(name)</c>.</returns>
    public string? Incomplete(string name)
    {
        if (!_incomplete.Contains(name, StringComparer.Ordinal))
            _incomplete.Add(name);
        return null;
    }

    /// <summary>One XPD020 naming every listed value (never its value), or none.</summary>
    /// <param name="provider">The provider, for the message.</param>
    public IReadOnlyList<Diagnostic> Diagnostics(CiProvider provider) =>
        _incomplete.Count == 0
            ? []
            : [DiagnosticCodes.Create(
                DiagnosticCodes.ProviderContextIncomplete,
                $"{ProviderDetection.DisplayName(provider)} values missing or malformed: {string.Join(", ", _incomplete)}. "
                + "They are unknown in this run; if the job runs in a container, pass the CI variables into it.")];

    /// <summary>The value trimmed; <see langword="null"/> when blank.</summary>
    public static string? Trimmed(string? value)
    {
        string? trimmed = value?.Trim();
        return string.IsNullOrEmpty(trimmed) ? null : trimmed;
    }

    /// <summary>An absolute <c>http</c> or <c>https</c> URL with a host, else <see langword="null"/>.</summary>
    public static Uri? HttpUrl(string? value) =>
        Uri.TryCreate(Trimmed(value), UriKind.Absolute, out Uri? uri)
            && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
            && uri.Host.Length > 0
            ? uri
            : null;

    /// <summary>A SHA as lowercase hex, 40 or 64 characters, else <see langword="null"/>.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Globalization",
        "CA1308:Normalize strings to uppercase",
        Justification = "SHAs are lowercase hex by convention (Spec 008 §2); the value is ASCII only.")]
    public static string? ShaOf(string? value)
    {
        string? sha = Trimmed(value);
        if (sha is null || (sha.Length != 40 && sha.Length != 64) || !sha.All(char.IsAsciiHexDigit))
            return null;
        return sha.ToLowerInvariant();
    }

    /// <summary>A positive decimal integer, else <see langword="null"/>.</summary>
    public static int? PositiveNumber(string? value) =>
        int.TryParse(Trimmed(value), NumberStyles.None, CultureInfo.InvariantCulture, out int number) && number > 0
            ? number
            : null;

    /// <summary>A timestamp with an offset or in UTC, converted to UTC; else <see langword="null"/>.</summary>
    public static DateTimeOffset? TimeOf(string? value) =>
        DateTimeOffset.TryParse(
            Trimmed(value), CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTimeOffset time)
            ? time.ToUniversalTime()
            : null;

    /// <summary>A short branch name: <c>refs/heads/</c> stripped; any other <c>refs/</c> value (a tag, a PR ref) is no branch.</summary>
    public static string? BranchOf(string? value)
    {
        string? branch = Trimmed(value);
        if (branch is null)
            return null;
        if (branch.StartsWith(HeadsPrefix, StringComparison.Ordinal))
            return Trimmed(branch[HeadsPrefix.Length..]);
        return branch.StartsWith("refs/", StringComparison.Ordinal) ? null : branch;
    }

    private T? Checked<T>(string variable, bool required, Func<string, T?> parse)
    {
        string? text = Text(variable);
        if (text is null)
        {
            if (required)
                Incomplete(variable);
            return default;
        }

        T? value = parse(text);
        if (value is null)
            Incomplete(variable);
        return value;
    }
}
